using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Modules.Couriers.Application;
using Mawi.Market.Modules.Couriers.Contracts;
using Mawi.Market.Modules.Couriers.Infrastructure;
using Mawi.Market.Modules.Couriers.Infrastructure.Persistence;
using Mawi.Market.Modules.Delivery.Application;
using Mawi.Market.Modules.Delivery.Contracts;
using Mawi.Market.Modules.Delivery.Infrastructure;
using Mawi.Market.Modules.Ordering.Application;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>Critérios de aceite da SPEC-LOG-003 (F5-BE-03 — Carteira append-only, ganho/hora e saque Pix para o próprio CPF).</summary>
[Collection(ApiCollection.Name)]
public sealed class CourierWalletTests(ApiFactory api)
{
    private async Task DrainDeliveryOutboxAsync()
    {
        var scopes = api.Services.GetRequiredService<IServiceScopeFactory>();
        while (await OutboxProcessor<DeliveryDbContext>.ProcessBatchAsync(scopes, NullLogger.Instance, CancellationToken.None) > 0)
        {
        }
    }

    private async Task EnsureAllExistingCouriersOfflineAsync()
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CouriersDbContext>();
        await db.Profiles.Where(p => p.IsOnline).ExecuteUpdateAsync(s => s.SetProperty(p => p.IsOnline, false));
    }

    [Fact]
    public async Task CA_LOG3_01_Credito_automatico_e_idempotente_apos_corrida_da_Rede_MAWI()
    {
        await EnsureAllExistingCouriersOfflineAsync();
        var (courier, profile, _) = await CouriersTests.RegisterAndApproveCourierAsync(api, fullName: "Entregador Carteira 1", goOnline: true);

        // Cria pedido pronto e completa corrida na Rede MAWI
        var shop = await OrderingTests.Shop(api);
        var consumer = await TestMarket.Consumer(api);
        (await OrderingTests.Put(consumer, shop.Calabresa)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await OrderingTests.Put(consumer, shop.Marguerita)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var order = await OrderingTests.Place(consumer, await TestMarket.Address(consumer), "cash_on_delivery");
        (await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/accept", new { })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await shop.Store.Owner.PostAsync($"/api/v1/seller/orders/{order.Id}/ready", null)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var refreshed = (await consumer.GetFromJsonAsync<OrderDto>($"/api/v1/me/orders/{order.Id}"))!;

        var dispatchResp = await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/dispatch-network", new { });
        dispatchResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var job = (await dispatchResp.Content.ReadFromJsonAsync<DispatchJobDto>())!;

        var offer = (await courier.GetFromJsonAsync<NetworkOfferDto>("/api/v1/courier/network/offers/current"))!;
        var active = (await (await courier.PostAsync($"/api/v1/courier/network/offers/{offer.OfferId}/accept", null)).Content.ReadFromJsonAsync<ActiveNetworkDeliveryDto>())!;
        (await courier.PostAsJsonAsync($"/api/v1/courier/network/deliveries/{active.DeliveryId}/pickup", new { pickupCode = refreshed.Number.ToString() })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await courier.PostAsJsonAsync($"/api/v1/courier/network/deliveries/{active.DeliveryId}/complete", new { code = refreshed.DeliveryCode })).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Drena Outbox do módulo delivery -> handler de Couriers credita na carteira
        await DrainDeliveryOutboxAsync();

        var wallet1 = (await courier.GetFromJsonAsync<CourierWalletDto>("/api/v1/courier/wallet"))!;
        wallet1.AvailableCents.ShouldBe(job.CourierPayoutCents);
        wallet1.TotalEarned30dCents.ShouldBe(job.CourierPayoutCents);
        wallet1.Entries.ShouldContain(e => e.Kind == "delivery_credit" && e.AmountCents == job.CourierPayoutCents);

        // Reprocessa o mesmo evento manualmente -> idempotência garante que saldo NÃO duplica!
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var handlers = scope.ServiceProvider.GetServices<IIntegrationEventHandler<NetworkDeliveryCompletedIntegrationEvent>>();
            var evt = new NetworkDeliveryCompletedIntegrationEvent(
                active.DeliveryId, order.Id, shop.Store.SellerId, profile.AccountId,
                job.DeliveryFeeCents, job.CourierPayoutCents, job.PlatformMarginCents, 600, DateTimeOffset.UtcNow);
            foreach (var h in handlers)
            {
                await h.Handle(evt, CancellationToken.None);
            }
        }

        var wallet2 = (await courier.GetFromJsonAsync<CourierWalletDto>("/api/v1/courier/wallet"))!;
        wallet2.AvailableCents.ShouldBe(job.CourierPayoutCents);
    }

    [Fact]
    public async Task CA_LOG3_02_Saque_Pix_proprio_CPF_bloqueia_terceiro_e_saldo_negativo_RN_LOG_06()
    {
        var (courier, profile, cpf) = await CouriersTests.RegisterAndApproveCourierAsync(api, fullName: "Entregador Saque 2", goOnline: false);
        var manager = TestMarket.WithPermissions(api, CouriersPermissions.Review, CouriersPermissions.Manage);

        // Credita R$ 50,00 via ajuste auditado
        var adj = await manager.PostAsJsonAsync($"/api/v1/admin/couriers/{profile.Id}/adjustments", new
        {
            signedAmountCents = 5000L,
            reason = "Crédito de bônus inicial para teste CA-LOG3-02",
        });
        adj.StatusCode.ShouldBe(HttpStatusCode.OK, await adj.Content.ReadAsStringAsync());

        // Tentar sacar para outro CPF falha com 422 (RN-LOG-06)
        var otherCpf = CouriersTests.GenerateValidCpf();
        var wrongPix = await courier.PostAsJsonAsync("/api/v1/courier/wallet/withdrawals", new
        {
            amountCents = 2000L,
            pixKey = otherCpf,
            idempotencyKey = Guid.NewGuid().ToString(),
        });
        wrongPix.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await TestMarket.CodeOf(wrongPix)).ShouldBe("couriers.pix_must_match_cpf");

        // Saca R$ 30,00 para o próprio CPF -> sucesso e saldo vai para R$ 20,00
        var idemKey = Guid.NewGuid().ToString();
        var okWithdraw = await courier.PostAsJsonAsync("/api/v1/courier/wallet/withdrawals", new
        {
            amountCents = 3000L,
            pixKey = cpf,
            idempotencyKey = idemKey,
        });
        okWithdraw.StatusCode.ShouldBe(HttpStatusCode.OK, await okWithdraw.Content.ReadAsStringAsync());
        var payout = (await okWithdraw.Content.ReadFromJsonAsync<CourierPayoutDto>())!;
        payout.Status.ShouldBe("completed");
        payout.ExternalRef.ShouldNotBeNullOrWhiteSpace();

        // Reenvio com mesma IdempotencyKey devolve o mesmo saque sem debitar de novo
        var replay = await courier.PostAsJsonAsync("/api/v1/courier/wallet/withdrawals", new
        {
            amountCents = 3000L,
            pixKey = cpf,
            idempotencyKey = idemKey,
        });
        replay.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await replay.Content.ReadFromJsonAsync<CourierPayoutDto>())!.Id.ShouldBe(payout.Id);

        var walletAfter = (await courier.GetFromJsonAsync<CourierWalletDto>("/api/v1/courier/wallet"))!;
        walletAfter.AvailableCents.ShouldBe(2000);

        // Tentar sacar R$ 25,00 (acima do saldo de R$ 20,00) falha com 409
        var overWithdraw = await courier.PostAsJsonAsync("/api/v1/courier/wallet/withdrawals", new
        {
            amountCents = 2500L,
            pixKey = cpf,
            idempotencyKey = Guid.NewGuid().ToString(),
        });
        overWithdraw.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(overWithdraw)).ShouldBe("couriers.insufficient_balance");
    }

    [Fact]
    public async Task CA_LOG3_03_e_04_Falha_do_gateway_gera_estorno_automatico_e_isolamento_entre_entregadores()
    {
        var (courierA, profileA, cpfA) = await CouriersTests.RegisterAndApproveCourierAsync(api, fullName: "Entregador Falha A", goOnline: false);
        var (courierB, _, _) = await CouriersTests.RegisterAndApproveCourierAsync(api, fullName: "Entregador Isolado B", goOnline: false);
        var manager = TestMarket.WithPermissions(api, CouriersPermissions.Review, CouriersPermissions.Manage);

        (await manager.PostAsJsonAsync($"/api/v1/admin/couriers/{profileA.Id}/adjustments", new
        {
            signedAmountCents = 4000L,
            reason = "Saldo inicial teste falha gateway CA-LOG3-03",
        })).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Simula falha técnica do gateway Pix no próximo saque
        api.Services.GetRequiredService<SimulatedCourierPayoutGateway>().EnqueueSimulatedFailure("Banco destino indisponível");

        var failedResp = await courierA.PostAsJsonAsync("/api/v1/courier/wallet/withdrawals", new
        {
            amountCents = 2500L,
            pixKey = cpfA,
            idempotencyKey = Guid.NewGuid().ToString(),
        });
        failedResp.StatusCode.ShouldBe(HttpStatusCode.OK, await failedResp.Content.ReadAsStringAsync());
        var failedPayout = (await failedResp.Content.ReadFromJsonAsync<CourierPayoutDto>())!;
        failedPayout.Status.ShouldBe("failed");
        failedPayout.FailureReason.ShouldNotBeNull();
        failedPayout.FailureReason!.ShouldContain("indisponível");

        // Saldo é integralmente devolvido via WithdrawalReversal
        var walletA = (await courierA.GetFromJsonAsync<CourierWalletDto>("/api/v1/courier/wallet"))!;
        walletA.AvailableCents.ShouldBe(4000);
        walletA.Entries.ShouldContain(e => e.Kind == "withdrawal_reversal" && e.AmountCents == 2500);

        // CA-LOG3-04: Isolamento — carteira de B é zerada e B não acessa lista admin de saques
        var walletB = (await courierB.GetFromJsonAsync<CourierWalletDto>("/api/v1/courier/wallet"))!;
        walletB.AvailableCents.ShouldBe(0);
        (await courierB.GetAsync("/api/v1/admin/couriers/withdrawals")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // Operador com couriers.manage vê o saque na lista administrativa
        var adminWithdrawals = (await manager.GetFromJsonAsync<List<CourierPayoutDto>>("/api/v1/admin/couriers/withdrawals"))!;
        adminWithdrawals.ShouldContain(p => p.Id == failedPayout.Id);
    }
}
