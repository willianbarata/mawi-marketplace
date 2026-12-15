using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Modules.Delivery.Application;
using Mawi.Market.Modules.Finance.Application;
using Mawi.Market.Modules.Finance.Contracts;
using Mawi.Market.Modules.Finance.Domain;
using Mawi.Market.Modules.Ordering.Application;
using Mawi.Market.Modules.Payments.Contracts;
using Mawi.Market.Modules.Payments.Infrastructure;
using Mawi.Market.SharedKernel.Time;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>SPEC-FIN-001: extrato mensal, débitos na entrega, estornos, ajustes com dupla alçada, CSV, NFS-e e isolamento.</summary>
[Collection(ApiCollection.Name)]
public sealed class FinanceTests(ApiFactory api)
{
    private async Task DrainPaymentsOutboxAsync()
    {
        await OutboxProcessor<PaymentsDbContext>.ProcessBatchAsync(
            api.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger.Instance,
            CancellationToken.None);
    }

    private string CurrentMonth() => FinancePeriod.FromTimestamp(api.Services.GetRequiredService<IClock>().UtcNow);

    private async Task DeliverOnDeliveryOrderAsync(PizzaShop shop, long expectedTotalCents = 8_000)
    {
        var consumer = await TestMarket.Consumer(api);
        // Calabresa 3000 + Refri 800 + ... ou Order100 (total 10000); aqui montamos pedido de 8000 (Calabresa 3000 + Marguerita 4400? Não: usamos Order100 ou Calabresa+Refri)
        if (expectedTotalCents == 10_000)
        {
            var (_, order, _) = await OrderingTests.Order100(api, shop, "cash_on_delivery");
            await CompleteDeliveryAsync(shop, consumer: null, order.Id);
            return;
        }

        // 2x Calabresa (6000) + 2x Refri (1400) + frete 600 = 8000 (exatos R$ 80,00)!
        (await OrderingTests.Put(consumer, shop.Calabresa, quantity: 2)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await OrderingTests.Put(consumer, shop.Refri, quantity: 2)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var order80 = await OrderingTests.Place(consumer, await TestMarket.Address(consumer), "cash_on_delivery");
        order80.TotalCents.ShouldBe(8_000);
        await CompleteDeliveryAsync(shop, consumer, order80.Id);
    }

    private async Task CompleteDeliveryAsync(PizzaShop shop, HttpClient? consumer, Guid orderId)
    {
        (await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{orderId}/accept", new { })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await shop.Store.Owner.PostAsync($"/api/v1/seller/orders/{orderId}/ready", null)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var (courier, courierId) = await TestMarket.Member(api, shop.Store, "courier", "courier");

        using var assign = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/seller/orders/{orderId}/courier") { Content = JsonContent.Create(new { courierAccountId = courierId }) };
        assign.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var delivery = (await (await shop.Store.Owner.SendAsync(assign)).Content.ReadFromJsonAsync<SellerDeliveryDto>())!;

        using var start = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/courier/deliveries/{delivery.Id}/start") { Content = JsonContent.Create(new { }) };
        start.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await courier.SendAsync(start)).StatusCode.ShouldBe(HttpStatusCode.OK);

        string? code = null;
        if (consumer is not null)
        {
            code = (await consumer.GetFromJsonAsync<OrderDto>($"/api/v1/me/orders/{orderId}"))!.DeliveryCode;
        }

        using var confirm = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/courier/deliveries/{delivery.Id}/confirm")
        {
            Content = JsonContent.Create(new { code, reason = code is null ? "Entrega direta" : (string?)null }),
        };
        confirm.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await courier.SendAsync(confirm)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CA_FIN_01_Pedido_online_confirmado_aparece_no_extrato_e_concilia_com_payments()
    {
        var shop = await OrderingTests.Shop(api);
        var (consumer, order, _) = await OrderingTests.Order100(api, shop, "pix");
        await OrderingTests.PayPix(api, consumer, order.Id);
        await DrainPaymentsOutboxAsync();

        var month = CurrentMonth();
        var statement = (await shop.Store.Owner.GetFromJsonAsync<SellerStatementDto>($"/api/v1/seller/finance/statement?month={month}"))!;
        statement.YearMonth.ShouldBe(month);
        statement.Summary.GrossCents.ShouldBe(10_000);
        statement.Summary.CommissionCents.ShouldBe(1_000);
        statement.Summary.ProcessingFeeCents.ShouldBe(0);
        statement.Summary.OnlineNetCents.ShouldBe(9_000);
        statement.Summary.NetCents.ShouldBe(9_000);
        var entry = statement.Entries.ShouldHaveSingleItem();
        entry.Kind.ShouldBe("order_payment");
        entry.OrderId.ShouldBe(order.Id);

        // RN-FIN-09: conciliação interna finance × payments bate sem divergência.
        var op = TestMarket.WithPermissions(api, FinancePermissions.Read);
        var rec = (await op.GetFromJsonAsync<ReconciliationDto>($"/api/v1/admin/finance/reconciliation?sellerId={shop.Store.SellerId}&month={month}"))!;
        rec.IsBalanced.ShouldBeTrue();
        rec.DeltaOnlineNetCents.ShouldBe(0);
        rec.DeltaCommissionCents.ShouldBe(0);
        rec.PaymentCount.ShouldBe(1);
    }

    [Fact]
    public async Task CA_FIN_02_Pedido_na_entrega_gera_debito_em_aberto_e_baixa_zera_saldo()
    {
        var shop = await OrderingTests.Shop(api);
        await DeliverOnDeliveryOrderAsync(shop, expectedTotalCents: 8_000);
        await DrainPaymentsOutboxAsync();

        var month = CurrentMonth();
        var statement = (await shop.Store.Owner.GetFromJsonAsync<SellerStatementDto>($"/api/v1/seller/finance/statement?month={month}"))!;
        statement.Summary.GrossCents.ShouldBe(8_000);
        statement.Summary.CommissionCents.ShouldBe(800);
        statement.Summary.OnDeliveryCommissionCents.ShouldBe(800);
        statement.Summary.NetCents.ShouldBe(-800);
        statement.Summary.OpenDebitCents.ShouldBe(800);
        var debit = statement.OpenDebits.ShouldHaveSingleItem();
        debit.AmountCents.ShouldBe(800);
        debit.Status.ShouldBe("open");

        // Operador quita o débito no backoffice.
        var op = TestMarket.WithPermissions(api, FinancePermissions.Read, FinancePermissions.Adjust);
        var settled = await op.PostAsJsonAsync($"/api/v1/admin/finance/debits/{debit.Id}/settle", new { reference = "FAT-2026-12-001" });
        settled.StatusCode.ShouldBe(HttpStatusCode.OK, await settled.Content.ReadAsStringAsync());
        var settledDto = (await settled.Content.ReadFromJsonAsync<DebitControlDto>())!;
        settledDto.Status.ShouldBe("settled");
        settledDto.SettlementReference.ShouldBe("FAT-2026-12-001");

        var after = (await shop.Store.Owner.GetFromJsonAsync<SellerStatementDto>($"/api/v1/seller/finance/statement?month={month}"))!;
        after.Summary.OpenDebitCents.ShouldBe(0);
        after.OpenDebits.ShouldBeEmpty();
    }

    [Fact]
    public async Task CA_FIN_03_Estorno_parcial_reverte_bruto_comissao_e_liquido_no_extrato()
    {
        var shop = await OrderingTests.Shop(api);
        var (consumer, order, _) = await OrderingTests.Order100(api, shop, "pix");
        await OrderingTests.PayPix(api, consumer, order.Id);
        (await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/accept", new { })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var opRefund = TestMarket.WithPermissions(api, PaymentsPermissions.Refund);
        (await opRefund.PostAsJsonAsync($"/api/v1/admin/orders/{order.Id}/refunds", new { amountCents = 3_000, reason = "Item faltando" })).StatusCode.ShouldBe(HttpStatusCode.OK);
        await DrainPaymentsOutboxAsync();

        var month = CurrentMonth();
        var statement = (await shop.Store.Owner.GetFromJsonAsync<SellerStatementDto>($"/api/v1/seller/finance/statement?month={month}"))!;
        statement.Summary.GrossCents.ShouldBe(10_000);
        statement.Summary.RefundedGrossCents.ShouldBe(3_000);
        statement.Summary.CommissionCents.ShouldBe(700);
        statement.Summary.OnlineNetCents.ShouldBe(6_300);
        statement.Summary.NetCents.ShouldBe(6_300);
        statement.Entries.Count.ShouldBe(2);
        statement.Entries.ShouldContain(e => e.Kind == "order_refund" && e.GrossCents == -3_000 && e.CommissionCents == -300 && e.NetCents == -2_700);

        var op = TestMarket.WithPermissions(api, FinancePermissions.Read);
        var rec = (await op.GetFromJsonAsync<ReconciliationDto>($"/api/v1/admin/finance/reconciliation?sellerId={shop.Store.SellerId}&month={month}"))!;
        rec.IsBalanced.ShouldBeTrue();
        rec.PaymentsOnlineNetCents.ShouldBe(6_300);
        rec.PaymentsCommissionCents.ShouldBe(700);
    }

    [Fact]
    public async Task CA_FIN_04_Reprocessamento_de_evento_e_idempotente_sem_duplicar_extrato()
    {
        var shop = await OrderingTests.Shop(api);
        var paymentId = Guid.CreateVersion7();
        var orderId = Guid.CreateVersion7();
        var evt = new PaymentConfirmedIntegrationEvent(paymentId, orderId, shop.Store.SellerId, 10_000, "pix", 1_000, 9_000, 55, api.Services.GetRequiredService<IClock>().UtcNow);

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var handlers = scope.ServiceProvider.GetServices<Mawi.Market.Application.Events.IIntegrationEventHandler<PaymentConfirmedIntegrationEvent>>().ToList();
            foreach (var h in handlers.Where(x => x.GetType().Namespace!.Contains("Finance")))
            {
                await h.Handle(evt, CancellationToken.None);
                await h.Handle(evt, CancellationToken.None);
            }
        }

        var statement = (await shop.Store.Owner.GetFromJsonAsync<SellerStatementDto>($"/api/v1/seller/finance/statement?month={CurrentMonth()}"))!;
        statement.Entries.ShouldHaveSingleItem();
        statement.Summary.NetCents.ShouldBe(9_000);
    }

    [Fact]
    public async Task CA_FIN_05_Ajuste_manual_respeita_limite_e_exige_segundo_operador_acima_de_50_reais()
    {
        var shop = await OrderingTests.Shop(api);
        var opA = TestMarket.WithPermissions(api, FinancePermissions.Read, FinancePermissions.Adjust, FinancePermissions.Approve);
        var opB = TestMarket.WithPermissions(api, FinancePermissions.Read, FinancePermissions.Adjust, FinancePermissions.Approve);
        var month = CurrentMonth();

        // 1) Ajuste <= R$ 50,00 (3000 centavos): aprova automaticamente e entra no extrato.
        using var reqSmall = new HttpRequestMessage(HttpMethod.Post, "/api/v1/admin/finance/adjustments")
        {
            Content = JsonContent.Create(new { sellerId = shop.Store.SellerId, kind = "credit", appliesToCommission = false, amountCents = 3_000, reason = "Bonificação campanha local", yearMonth = month }),
        };
        reqSmall.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var smallResp = await opA.SendAsync(reqSmall);
        smallResp.StatusCode.ShouldBe(HttpStatusCode.Created, await smallResp.Content.ReadAsStringAsync());
        var small = (await smallResp.Content.ReadFromJsonAsync<ManualAdjustmentDto>())!;
        small.Status.ShouldBe("approved");
        small.LedgerEntryId.ShouldNotBeNull();

        // 2) Ajuste > R$ 50,00 (12000 centavos): fica pendente de aprovação.
        using var reqBig = new HttpRequestMessage(HttpMethod.Post, "/api/v1/admin/finance/adjustments")
        {
            Content = JsonContent.Create(new { sellerId = shop.Store.SellerId, kind = "credit", appliesToCommission = false, amountCents = 12_000, reason = "Ressarcimento de erro operacional", yearMonth = month }),
        };
        reqBig.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var bigResp = await opA.SendAsync(reqBig);
        bigResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var big = (await bigResp.Content.ReadFromJsonAsync<ManualAdjustmentDto>())!;
        big.Status.ShouldBe("pending_approval");
        big.RequiresSecondApproval.ShouldBeTrue();
        big.LedgerEntryId.ShouldBeNull();

        // Ainda não entrou no extrato (só os R$ 30,00).
        var before = (await shop.Store.Owner.GetFromJsonAsync<SellerStatementDto>($"/api/v1/seller/finance/statement?month={month}"))!;
        before.Summary.AdjustmentsNetCents.ShouldBe(3_000);

        // Mesmo operador A tentando aprovar → 403 finance.self_approval_forbidden.
        var selfApprove = await opA.PostAsJsonAsync($"/api/v1/admin/finance/adjustments/{big.Id}/approve", new { note = "Aprovando eu mesmo" });
        selfApprove.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await TestMarket.CodeOf(selfApprove)).ShouldBe("finance.self_approval_forbidden");

        // Operador B aprova → entra no extrato.
        var approvedResp = await opB.PostAsJsonAsync($"/api/v1/admin/finance/adjustments/{big.Id}/approve", new { note = "Validado no comprovante" });
        approvedResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var approved = (await approvedResp.Content.ReadFromJsonAsync<ManualAdjustmentDto>())!;
        approved.Status.ShouldBe("approved");
        approved.LedgerEntryId.ShouldNotBeNull();

        var after = (await shop.Store.Owner.GetFromJsonAsync<SellerStatementDto>($"/api/v1/seller/finance/statement?month={month}"))!;
        after.Summary.AdjustmentsNetCents.ShouldBe(15_000);
        after.Summary.NetCents.ShouldBe(15_000);
    }

    [Fact]
    public async Task CA_FIN_06_Exportacao_CSV_mensal_retorna_text_csv_com_BOM_e_totais()
    {
        var shop = await OrderingTests.Shop(api);
        var (consumer, order, _) = await OrderingTests.Order100(api, shop, "pix");
        await OrderingTests.PayPix(api, consumer, order.Id);
        await DrainPaymentsOutboxAsync();

        var month = CurrentMonth();
        var resp = await shop.Store.Owner.GetAsync($"/api/v1/seller/finance/statement.csv?month={month}");
        resp.StatusCode.ShouldBe(HttpStatusCode.OK);
        resp.Content.Headers.ContentType!.MediaType.ShouldBe("text/csv");

        var bytes = await resp.Content.ReadAsByteArrayAsync();
        bytes[0].ShouldBe((byte)0xEF);
        bytes[1].ShouldBe((byte)0xBB);
        bytes[2].ShouldBe((byte)0xBF);
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        text.ShouldContain("Data;Tipo;Pedido;Metodo;Descricao;");
        text.ShouldContain("Pagamento online");
        text.ShouldContain($"TOTAL {month}");
        text.ShouldContain("9000");
    }

    [Fact]
    public async Task CA_FIN_07_NFSe_mensal_calcula_comissao_liquida_e_e_idempotente()
    {
        var shop = await OrderingTests.Shop(api);
        var month = CurrentMonth();
        var op = TestMarket.WithPermissions(api, FinancePermissions.Approve);

        // Sem comissão no mês → finance.nothing_to_invoice (409).
        var emptyResp = await op.PostAsJsonAsync("/api/v1/admin/finance/invoices/issue", new { sellerId = shop.Store.SellerId, yearMonth = month });
        emptyResp.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(emptyResp)).ShouldBe("finance.nothing_to_invoice");

        // Pedido online R$ 100 (comissão R$ 10) + pedido na entrega R$ 80 (comissão R$ 8) → base R$ 18,00.
        var (consumer, order, _) = await OrderingTests.Order100(api, shop, "pix");
        await OrderingTests.PayPix(api, consumer, order.Id);
        await DeliverOnDeliveryOrderAsync(shop, expectedTotalCents: 8_000);
        await DrainPaymentsOutboxAsync();

        var firstResp = await op.PostAsJsonAsync("/api/v1/admin/finance/invoices/issue", new { sellerId = shop.Store.SellerId, yearMonth = month });
        firstResp.StatusCode.ShouldBe(HttpStatusCode.OK, await firstResp.Content.ReadAsStringAsync());
        var first = (await firstResp.Content.ReadFromJsonAsync<CommissionInvoiceDto>())!;
        first.CommissionBaseCents.ShouldBe(1_800);
        first.Provider.ShouldBe("simulated");
        first.InvoiceNumber.ShouldStartWith("SIM-");

        // Segunda chamada para mesma loja e mês retorna a mesma nota (idempotente).
        var second = (await (await op.PostAsJsonAsync("/api/v1/admin/finance/invoices/issue", new { sellerId = shop.Store.SellerId, yearMonth = month })).Content.ReadFromJsonAsync<CommissionInvoiceDto>())!;
        second.Id.ShouldBe(first.Id);
        second.InvoiceNumber.ShouldBe(first.InvoiceNumber);

        // Loja consulta suas NFS-e.
        var sellerInvoices = (await shop.Store.Owner.GetFromJsonAsync<List<CommissionInvoiceDto>>("/api/v1/seller/finance/invoices"))!;
        sellerInvoices.ShouldHaveSingleItem().Id.ShouldBe(first.Id);
    }

    [Fact]
    public async Task CA_FIN_08_Apenas_dono_e_financeiro_acessam_e_isolamento_entre_lojas()
    {
        var shopA = await OrderingTests.Shop(api);
        var shopB = await TestMarket.ApprovedStore(api);
        var (consumer, order, _) = await OrderingTests.Order100(api, shopA, "pix");
        await OrderingTests.PayPix(api, consumer, order.Id);
        await DrainPaymentsOutboxAsync();

        var month = CurrentMonth();
        var (attendant, _) = await TestMarket.Member(api, shopA.Store, "attendant");
        var (manager, _) = await TestMarket.Member(api, shopA.Store, "manager");
        var (finance, _) = await TestMarket.Member(api, shopA.Store, "finance");

        (await attendant.GetAsync($"/api/v1/seller/finance/statement?month={month}")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await manager.GetAsync($"/api/v1/seller/finance/statement?month={month}")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await attendant.GetAsync($"/api/v1/seller/finance/statement.csv?month={month}")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await manager.GetAsync("/api/v1/seller/finance/invoices")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // Papel finance acessa normalmente.
        var financeView = (await finance.GetFromJsonAsync<SellerStatementDto>($"/api/v1/seller/finance/statement?month={month}"))!;
        financeView.Entries.ShouldHaveSingleItem();

        // Loja B nunca vê dados da Loja A.
        var otherView = (await shopB.Owner.GetFromJsonAsync<SellerStatementDto>($"/api/v1/seller/finance/statement?month={month}"))!;
        otherView.Entries.ShouldBeEmpty();
        otherView.Summary.GrossCents.ShouldBe(0);
    }
}
