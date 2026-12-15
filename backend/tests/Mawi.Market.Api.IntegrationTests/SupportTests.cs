using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Modules.Finance.Application;
using Mawi.Market.Modules.Finance.Domain;
using Mawi.Market.Modules.Payments.Contracts;
using Mawi.Market.Modules.Payments.Infrastructure;
using Mawi.Market.Modules.Support.Application;
using Mawi.Market.Modules.Support.Contracts;
using Mawi.Market.Modules.Support.Domain;
using Mawi.Market.SharedKernel.Time;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>SPEC-SUP-001: chamados por pedido, notas internas, SLA 48h, reembolso auditado refletido no extrato financeiro e isolamento.</summary>
[Collection(ApiCollection.Name)]
public sealed class SupportTests(ApiFactory api)
{
    private async Task DrainPaymentsOutboxAsync()
    {
        await OutboxProcessor<PaymentsDbContext>.ProcessBatchAsync(
            api.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger.Instance,
            CancellationToken.None);
    }

    private static async Task<SupportTicketDto> OpenTicketAsync(HttpClient consumer, Guid orderId, string reason = SupportReasons.ItemMissing, string description = "Faltou um item do meu pedido", long? disputedCents = 3_000)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/me/orders/{orderId}/support")
        {
            Content = JsonContent.Create(new { reason, description, disputedCents }),
        };
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var resp = await consumer.SendAsync(req);
        resp.StatusCode.ShouldBe(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        return (await resp.Content.ReadFromJsonAsync<SupportTicketDto>())!;
    }

    [Fact]
    public async Task CA_SUP_01_Consumidor_abre_chamado_e_aparece_para_cliente_loja_e_backoffice()
    {
        var shop = await OrderingTests.Shop(api);
        var (consumer, order, _) = await OrderingTests.Order100(api, shop, "pix");
        await OrderingTests.PayPix(api, consumer, order.Id);

        var ticket = await OpenTicketAsync(consumer, order.Id);
        ticket.Status.ShouldBe("open");
        ticket.OrderId.ShouldBe(order.Id);
        ticket.DisputedCents.ShouldBe(3_000);
        ticket.DisputeFrozen.ShouldBeTrue();
        ticket.Messages.ShouldHaveSingleItem();

        var myList = (await consumer.GetFromJsonAsync<List<SupportTicketSummaryDto>>($"/api/v1/me/support/tickets?orderId={order.Id}"))!;
        myList.ShouldHaveSingleItem().Id.ShouldBe(ticket.Id);

        var sellerList = (await shop.Store.Owner.GetFromJsonAsync<List<SupportTicketSummaryDto>>("/api/v1/seller/support/tickets"))!;
        sellerList.ShouldHaveSingleItem().Id.ShouldBe(ticket.Id);

        var op = TestMarket.WithPermissions(api, SupportPermissions.Read);
        var adminList = (await op.GetFromJsonAsync<List<SupportTicketSummaryDto>>($"/api/v1/admin/support/tickets?sellerId={shop.Store.SellerId}"))!;
        adminList.ShouldHaveSingleItem().Id.ShouldBe(ticket.Id);
    }

    [Fact]
    public async Task CA_SUP_02_Terceiro_nao_acessa_e_nao_abre_segundo_chamado_no_mesmo_pedido()
    {
        var shop = await OrderingTests.Shop(api);
        var (consumer, order, _) = await OrderingTests.Order100(api, shop, "cash_on_delivery");
        var stranger = await TestMarket.Consumer(api);

        // Outro consumidor não abre chamado em pedido alheio.
        using var foreign = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/me/orders/{order.Id}/support")
        {
            Content = JsonContent.Create(new { reason = SupportReasons.ItemMissing, description = "Tentando abrir em pedido alheio", disputedCents = 0 }),
        };
        foreign.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await stranger.SendAsync(foreign)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var ticket = await OpenTicketAsync(consumer, order.Id, disputedCents: 0);
        (await stranger.GetAsync($"/api/v1/me/support/tickets/{ticket.Id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Segundo chamado aberto no mesmo pedido → 409 support.already_open.
        using var second = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/me/orders/{order.Id}/support")
        {
            Content = JsonContent.Create(new { reason = SupportReasons.LateDelivery, description = "Segundo chamado no mesmo pedido", disputedCents = 0 }),
        };
        second.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var conflict = await consumer.SendAsync(second);
        conflict.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(conflict)).ShouldBe("support.already_open");
    }

    [Fact]
    public async Task CA_SUP_03_Loja_responde_e_nota_interna_nunca_vaza_para_cliente_ou_loja()
    {
        var shop = await OrderingTests.Shop(api);
        var (consumer, order, _) = await OrderingTests.Order100(api, shop, "cash_on_delivery");
        var ticket = await OpenTicketAsync(consumer, order.Id, disputedCents: 0);

        // Loja responde → marca SellerRepliedAt.
        using var sellerReply = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/seller/support/tickets/{ticket.Id}/messages")
        {
            Content = JsonContent.Create(new { body = "Pedimos desculpas, já estamos enviando o item." }),
        };
        sellerReply.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var afterSeller = (await (await shop.Store.Owner.SendAsync(sellerReply)).Content.ReadFromJsonAsync<SupportTicketDto>())!;
        afterSeller.SellerRepliedAt.ShouldNotBeNull();
        afterSeller.Status.ShouldBe("waiting_customer");

        // Operador grava nota interna + resposta pública.
        var op = TestMarket.WithPermissions(api, SupportPermissions.Read, SupportPermissions.Manage);
        using var internalNote = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/admin/support/tickets/{ticket.Id}/messages")
        {
            Content = JsonContent.Create(new { body = "NOTA INTERNA: conferir reincidência da loja", @internal = true }),
        };
        internalNote.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var adminView = (await (await op.SendAsync(internalNote)).Content.ReadFromJsonAsync<SupportTicketDto>())!;
        adminView.Messages.ShouldContain(m => m.Internal && m.Body.Contains("NOTA INTERNA"));

        // Nem cliente nem loja veem a nota interna.
        var customerView = (await consumer.GetFromJsonAsync<SupportTicketDto>($"/api/v1/me/support/tickets/{ticket.Id}"))!;
        customerView.Messages.ShouldNotContain(m => m.Internal || m.Body.Contains("NOTA INTERNA"));

        var sellerView = (await shop.Store.Owner.GetFromJsonAsync<SupportTicketDto>($"/api/v1/seller/support/tickets/{ticket.Id}"))!;
        sellerView.Messages.ShouldNotContain(m => m.Internal || m.Body.Contains("NOTA INTERNA"));
    }

    [Fact]
    public async Task CA_SUP_04_Reembolso_parcial_pelo_chamado_estorna_pagamento_e_aparece_no_extrato_financeiro()
    {
        var shop = await OrderingTests.Shop(api);
        var (consumer, order, _) = await OrderingTests.Order100(api, shop, "pix");
        await OrderingTests.PayPix(api, consumer, order.Id);
        var ticket = await OpenTicketAsync(consumer, order.Id, disputedCents: 3_000);

        var op = TestMarket.WithPermissions(api, SupportPermissions.Read, SupportPermissions.Manage, PaymentsPermissions.Refund);
        using var refundReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/admin/support/tickets/{ticket.Id}/refund")
        {
            Content = JsonContent.Create(new { amountCents = 3_000, reason = "Item faltante confirmado", closeTicket = true }),
        };
        refundReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var resp = await op.SendAsync(refundReq);
        resp.StatusCode.ShouldBe(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        var dto = (await resp.Content.ReadFromJsonAsync<SupportTicketDto>())!;
        dto.RefundedCents.ShouldBe(3_000);
        dto.LastRefundId.ShouldNotBeNull();
        dto.Status.ShouldBe("resolved");
        dto.Resolution.ShouldBe("partial_refund");
        dto.DisputeFrozen.ShouldBeFalse();

        // Drena o Outbox de Payments → extrato Financeiro da loja (Etapa 3) reflete R$ 100 - R$ 30 = R$ 63 líquido e R$ 7 comissão!
        await DrainPaymentsOutboxAsync();
        var month = FinancePeriod.FromTimestamp(api.Services.GetRequiredService<IClock>().UtcNow);
        var statement = (await shop.Store.Owner.GetFromJsonAsync<SellerStatementDto>($"/api/v1/seller/finance/statement?month={month}"))!;
        statement.Summary.GrossCents.ShouldBe(10_000);
        statement.Summary.RefundedGrossCents.ShouldBe(3_000);
        statement.Summary.CommissionCents.ShouldBe(700);
        statement.Summary.OnlineNetCents.ShouldBe(6_300);
        statement.Entries.ShouldContain(e => e.Kind == "order_refund" && e.GrossCents == -3_000 && e.NetCents == -2_700);
    }

    [Fact]
    public async Task CA_SUP_05_Sem_resposta_da_loja_em_48h_SLA_decide_a_favor_do_consumidor_e_estorna()
    {
        var shop = await OrderingTests.Shop(api);
        var (consumer, order, _) = await OrderingTests.Order100(api, shop, "pix");
        await OrderingTests.PayPix(api, consumer, order.Id);
        var ticket = await OpenTicketAsync(consumer, order.Id, disputedCents: 3_000);
        ticket.DisputeFrozen.ShouldBeTrue();

        // Avança o relógio para além das 48 h sem resposta da loja (RN-SUP-02).
        await using var host = api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IClock>(new FixedClock(ticket.SellerReplyDueAt.AddMinutes(5)))));
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var resolved = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new ProcessSupportSlaCommand());
            resolved.IsSuccess.ShouldBeTrue();
            resolved.Value.ShouldBeGreaterThanOrEqualTo(1);
        }

        var after = (await consumer.GetFromJsonAsync<SupportTicketDto>($"/api/v1/me/support/tickets/{ticket.Id}"))!;
        after.Status.ShouldBe("resolved");
        after.Resolution.ShouldBe("sla_auto_favor_customer");
        after.DisputeFrozen.ShouldBeFalse();
        after.RefundedCents.ShouldBe(3_000);

        await DrainPaymentsOutboxAsync();
        var month = FinancePeriod.FromTimestamp(api.Services.GetRequiredService<IClock>().UtcNow);
        var statement = (await shop.Store.Owner.GetFromJsonAsync<SellerStatementDto>($"/api/v1/seller/finance/statement?month={month}"))!;
        statement.Summary.RefundedGrossCents.ShouldBe(3_000);
        statement.Summary.OnlineNetCents.ShouldBe(6_300);
    }

    [Fact]
    public async Task CA_SUP_06_Reembolso_invalido_ou_sem_permissao_e_recusado()
    {
        var shop = await OrderingTests.Shop(api);
        var (consumer, order, _) = await OrderingTests.Order100(api, shop, "pix");
        await OrderingTests.PayPix(api, consumer, order.Id);
        var ticket = await OpenTicketAsync(consumer, order.Id);

        // Operador só com support.manage (sem payments.refund) → 403.
        var noRefundPerm = TestMarket.WithPermissions(api, SupportPermissions.Read, SupportPermissions.Manage);
        using var forbiddenReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/admin/support/tickets/{ticket.Id}/refund")
        {
            Content = JsonContent.Create(new { amountCents = 1_000, reason = "Motivo válido", closeTicket = false }),
        };
        forbiddenReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await noRefundPerm.SendAsync(forbiddenReq)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // Operador com permissão, mas sem motivo ou valor maior que o pedido → 400.
        var op = TestMarket.WithPermissions(api, SupportPermissions.Read, SupportPermissions.Manage, PaymentsPermissions.Refund);
        using var badReason = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/admin/support/tickets/{ticket.Id}/refund")
        {
            Content = JsonContent.Create(new { amountCents = 1_000, reason = "ok", closeTicket = false }),
        };
        badReason.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await op.SendAsync(badReason)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        using var tooBig = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/admin/support/tickets/{ticket.Id}/refund")
        {
            Content = JsonContent.Create(new { amountCents = 50_000, reason = "Valor maior que o pedido", closeTicket = false }),
        };
        tooBig.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await op.SendAsync(tooBig)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CA_SUP_07_Isolamento_entre_lojas_e_papeis_da_equipe()
    {
        var shopA = await OrderingTests.Shop(api);
        var shopB = await TestMarket.ApprovedStore(api);
        var (consumer, order, _) = await OrderingTests.Order100(api, shopA, "cash_on_delivery");
        var ticket = await OpenTicketAsync(consumer, order.Id, disputedCents: 0);

        // Cozinha e entregador recebem 403; atendente acessa normalmente.
        var (kitchen, _) = await TestMarket.Member(api, shopA.Store, "kitchen");
        var (attendant, _) = await TestMarket.Member(api, shopA.Store, "attendant");
        (await kitchen.GetAsync("/api/v1/seller/support/tickets")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await attendant.GetFromJsonAsync<List<SupportTicketSummaryDto>>("/api/v1/seller/support/tickets"))!.ShouldHaveSingleItem().Id.ShouldBe(ticket.Id);

        // Loja B não vê nem acessa o chamado da Loja A.
        (await shopB.Owner.GetFromJsonAsync<List<SupportTicketSummaryDto>>("/api/v1/seller/support/tickets"))!.ShouldBeEmpty();
        (await shopB.Owner.GetAsync($"/api/v1/seller/support/tickets/{ticket.Id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
