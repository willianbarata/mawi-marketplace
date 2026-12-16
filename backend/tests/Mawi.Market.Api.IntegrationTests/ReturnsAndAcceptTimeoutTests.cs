using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Modules.Catalog.Application;
using Mawi.Market.Modules.Finance.Application;
using Mawi.Market.Modules.Finance.Domain;
using Mawi.Market.Modules.Ordering.Application;
using Mawi.Market.Modules.Ordering.Infrastructure.Persistence;
using Mawi.Market.Modules.Payments.Application;
using Mawi.Market.Modules.Payments.Infrastructure;
using Mawi.Market.Modules.Taxonomy.Application;
using Mawi.Market.SharedKernel.Time;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>SPEC-MKT-002 — prazo de aceite em Lojas (2 h), indicador de cancelamento, confirmação pickup e devolução/arrependimento.</summary>
[Collection(ApiCollection.Name)]
public sealed class ReturnsAndAcceptTimeoutTests(ApiFactory api)
{
    private sealed record RetailOffer(TestStore Store, Guid ProductId, Guid VariantId, long PriceCents);

    private async Task<Guid> StoreCategoryId(string name = "Utilidades domésticas") =>
        (await api.CreateClient().GetFromJsonAsync<List<CategoryNodeDto>>("/api/v1/public/categories?vertical=stores"))!
            .SelectMany(n => n.Children.Prepend(n))
            .First(n => n.Name == name)
            .Id;

    private async Task<RetailOffer> CreateRetailStoreAsync(string productName, string sku, long priceCents, int stockOnHand = 10)
    {
        var store = await TestMarket.ApprovedStore(api);
        var categoryId = await StoreCategoryId();
        var created = await store.Owner.PostAsJsonAsync("/api/v1/seller/catalog/products", new
        {
            categoryId,
            name = productName,
            description = "Produto de teste para devolução",
            brand = "Marca Local",
            weightGrams = 400,
            widthCm = 20,
            heightCm = 10,
            lengthCm = 25,
            attributes = new Dictionary<string, string>(),
            variants = new[]
            {
                new
                {
                    sku,
                    name = "Padrão",
                    options = new Dictionary<string, string> { ["modelo"] = "Padrão" },
                    barcode = (string?)null,
                    priceCents,
                    promoPriceCents = (long?)null,
                    promoStartsAt = (DateTimeOffset?)null,
                    promoEndsAt = (DateTimeOffset?)null,
                    stockOnHand,
                    active = true,
                },
            },
        });
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var product = (await created.Content.ReadFromJsonAsync<ProductDto>())!;
        (await store.Owner.PostAsync($"/api/v1/seller/catalog/products/{product.Id}/publish", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        return new RetailOffer(store, product.Id, product.Variants.Single().Id, priceCents);
    }

    private async Task<(HttpClient Consumer, PlacedCheckoutDto Checkout, Guid OrderId)> PlaceAndPayRetailOrderAsync(
        RetailOffer offer,
        int quantity = 1,
        bool pickup = true)
    {
        var consumer = await TestMarket.Consumer(api);
        (await consumer.PutAsJsonAsync("/api/v1/me/market/cart/lines", new
        {
            productId = offer.ProductId,
            variantId = offer.VariantId,
            quantity,
        })).StatusCode.ShouldBe(HttpStatusCode.OK);

        Guid? addressId = null;
        if (pickup)
        {
            (await consumer.PutAsJsonAsync($"/api/v1/me/market/cart/stores/{offer.Store.SellerId}/fulfillment", new { fulfillmentMode = "pickup" }))
                .StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        else
        {
            addressId = await TestMarket.Address(consumer);
        }

        using var placeReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/me/checkouts")
        {
            Content = JsonContent.Create(new { addressId, paymentMethod = "pix" }),
        };
        placeReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var placeResp = await consumer.SendAsync(placeReq);
        placeResp.StatusCode.ShouldBe(HttpStatusCode.Created, await placeResp.Content.ReadAsStringAsync());
        var placed = (await placeResp.Content.ReadFromJsonAsync<PlacedCheckoutDto>())!;

        using var payStartReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/me/checkouts/{placed.CheckoutId}/payment")
        {
            Content = JsonContent.Create(new { }),
        };
        payStartReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var payment = (await (await consumer.SendAsync(payStartReq)).Content.ReadFromJsonAsync<CheckoutPaymentDto>())!;
        (await api.CreateClient().PostAsync($"/api/v1/dev/payments/{payment.Id}/pay", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        return (consumer, placed, placed.Orders.Single().OrderId);
    }

    private async Task DeliverPickupOrderAsync(TestStore store, HttpClient consumer, Guid orderId)
    {
        (await store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{orderId}/accept", new { prepMinutes = 20 }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await store.Owner.PostAsync($"/api/v1/seller/orders/{orderId}/ready", null))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        var code = (await consumer.GetFromJsonAsync<OrderDto>($"/api/v1/me/orders/{orderId}"))!.DeliveryCode!;
        code.Length.ShouldBe(4);
        var confirmResp = await store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{orderId}/pickup-confirm", new { code });
        confirmResp.StatusCode.ShouldBe(HttpStatusCode.OK, await confirmResp.Content.ReadAsStringAsync());
    }

    private async Task BackdateDeliveredAtAsync(Guid orderId, int daysAgo)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrderingDbContext>();
        var target = DateTimeOffset.UtcNow.AddDays(-daysAgo);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE ordering.orders SET finished_at = {target} WHERE id = {orderId}
            """);
    }

    private static async Task<HttpResponseMessage> RequestReturnRawAsync(HttpClient consumer, Guid orderId, object body)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/me/orders/{orderId}/return")
        {
            Content = JsonContent.Create(body),
        };
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await consumer.SendAsync(req);
    }

    private static async Task<HttpResponseMessage> ConfirmReceiptRawAsync(HttpClient owner, Guid returnId, bool restock = false)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/seller/returns/{returnId}/confirm-receipt")
        {
            Content = JsonContent.Create(new { restock }),
        };
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await owner.SendAsync(req);
    }

    private async Task DrainPaymentsOutboxAsync()
    {
        await OutboxProcessor<PaymentsDbContext>.ProcessBatchAsync(
            api.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger.Instance,
            CancellationToken.None);
    }

    private string CurrentMonth() => FinancePeriod.FromTimestamp(api.Services.GetRequiredService<IClock>().UtcNow);

    [Fact]
    public async Task CA_MKT_03_Arrependimento_em_5_dias_aprova_automatico_e_reembolsa_no_recebimento_ou_apos_7_dias()
    {
        // Fluxo A: entrega há 5 dias -> arrependimento aprovado automaticamente -> loja confirma recebimento -> reembolso integral.
        var offer = await CreateRetailStoreAsync("Aspirador Portátil", "ASP-01", 12_000, stockOnHand: 6);
        var (consumerA, checkoutA, orderA) = await PlaceAndPayRetailOrderAsync(offer, quantity: 1, pickup: false);
        await DrainPaymentsOutboxAsync();
        (await offer.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{orderA}/accept", new { prepMinutes = 20 })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await offer.Store.Owner.PostAsync($"/api/v1/seller/orders/{orderA}/ready", null)).StatusCode.ShouldBe(HttpStatusCode.OK);
        // Marca entrega via courier ou atualização de delivered com 5 dias atrás (para testar entrega com frete incluso no reembolso integral RN-MKT-07).
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrderingDbContext>();
            var deliveredAt = DateTimeOffset.UtcNow.AddDays(-5);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE ordering.orders SET status = {"Delivered"}, finished_at = {deliveredAt} WHERE id = {orderA}
                """);
        }

        var retRespA = await RequestReturnRawAsync(consumerA, orderA, new { reason = "regret", logisticsMode = "drop_off_store" });
        retRespA.StatusCode.ShouldBe(HttpStatusCode.Created, await retRespA.Content.ReadAsStringAsync());
        var retA = (await retRespA.Content.ReadFromJsonAsync<ReturnDto>())!;
        retA.Status.ShouldBe("approved"); // aprovação automática CDC art. 49
        retA.RefundAmountCents.ShouldBe(12_600); // produto 12.000 + frete 600 (RN-MKT-07)
        retA.StoreConfirmDeadline.ShouldNotBeNull();

        // Consumidor sinaliza devolução e loja confirma recebimento.
        (await consumerA.PostAsync($"/api/v1/me/returns/{retA.Id}/mark-returned", null)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var confirmA = await ConfirmReceiptRawAsync(offer.Store.Owner, retA.Id, restock: false);
        confirmA.StatusCode.ShouldBe(HttpStatusCode.OK, await confirmA.Content.ReadAsStringAsync());
        (await confirmA.Content.ReadFromJsonAsync<ReturnDto>())!.Status.ShouldBe("refunded");

        // Cobrança e extrato refletem o estorno integral.
        var payA = (await consumerA.GetFromJsonAsync<CheckoutPaymentDto>($"/api/v1/me/checkouts/{checkoutA.CheckoutId}/payment"))!;
        payA.Status.ShouldBe("refunded");
        payA.RefundedCents.ShouldBe(12_600);

        await DrainPaymentsOutboxAsync();
        var stmt = (await offer.Store.Owner.GetFromJsonAsync<SellerStatementDto>($"/api/v1/seller/finance/statement?month={CurrentMonth()}"))!;
        stmt.Summary.OnlineNetCents.ShouldBe(0);
        stmt.Entries.ShouldContain(e => e.Kind == "order_refund");

        // Fluxo B: arrependimento aprovado automaticamente -> 7 dias sem resposta da loja -> reembolso automático pela rotina!
        var (consumerB, checkoutB, orderB) = await PlaceAndPayRetailOrderAsync(offer, quantity: 1, pickup: true);
        await DeliverPickupOrderAsync(offer.Store, consumerB, orderB);
        await BackdateDeliveredAtAsync(orderB, daysAgo: 5);

        var retB = (await (await RequestReturnRawAsync(consumerB, orderB, new { reason = "regret" })).Content.ReadFromJsonAsync<ReturnDto>())!;
        retB.Status.ShouldBe("approved");

        await using var host = api.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.AddSingleton<IClock>(new FixedClock(retB.StoreConfirmDeadline!.Value.AddMinutes(5)))));
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var res = (await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new ProcessOrderTimeoutsCommand())).Value;
            res.ReturnsAutoRefunded.ShouldBeGreaterThanOrEqualTo(1);
        }

        (await consumerB.GetFromJsonAsync<ReturnDto>($"/api/v1/me/orders/{orderB}/return"))!.Status.ShouldBe("refunded");
        var payB = (await consumerB.GetFromJsonAsync<CheckoutPaymentDto>($"/api/v1/me/checkouts/{checkoutB.CheckoutId}/payment"))!;
        payB.Status.ShouldBe("refunded");
        payB.RefundedCents.ShouldBe(12_000);
    }

    [Fact]
    public async Task CA_MKT_04_Pedido_de_lojas_nao_aceito_no_prazo_expira_estorna_e_conta_no_indicador_da_loja()
    {
        var offer = await CreateRetailStoreAsync("Sanduicheira Grill", "SAND-01", 8_500, stockOnHand: 5);
        var (consumer, checkout, orderId) = await PlaceAndPayRetailOrderAsync(offer, quantity: 2, pickup: true);

        // Pedido de Lojas recebe prazo de aceite de 120 min (2 h), diferente dos 8 min de restaurantes (RN-MKT-05).
        var order = (await consumer.GetFromJsonAsync<OrderDto>($"/api/v1/me/orders/{orderId}"))!;
        order.Status.ShouldBe("awaiting_acceptance");
        order.IsRetail.ShouldBeTrue();
        order.AcceptDeadline.ShouldNotBeNull();
        (order.AcceptDeadline!.Value - order.PlacedAt).TotalMinutes.ShouldBeGreaterThan(100);

        // Avança o relógio além do prazo de 2 h e executa rotina de prazos.
        await using var host = api.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.AddSingleton<IClock>(new FixedClock(order.AcceptDeadline!.Value.AddMinutes(1)))));
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var res = (await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new ProcessOrderTimeoutsCommand())).Value;
            res.Expired.ShouldBeGreaterThanOrEqualTo(1);
        }

        // Pedido expirado, pagamento estornado e estoque devolvido.
        (await consumer.GetFromJsonAsync<OrderDto>($"/api/v1/me/orders/{orderId}"))!.Status.ShouldBe("expired");
        var payment = (await consumer.GetFromJsonAsync<CheckoutPaymentDto>($"/api/v1/me/checkouts/{checkout.CheckoutId}/payment"))!;
        payment.Status.ShouldBe("refunded");
        payment.RefundedCents.ShouldBe(17_000);

        var prod = (await offer.Store.Owner.GetFromJsonAsync<ProductDto>($"/api/v1/seller/catalog/products/{offer.ProductId}"))!;
        prod.Variants.Single().AvailableStock.ShouldBe(5);

        // Conta no indicador de cancelamento da loja (CA-MKT-04).
        var metrics = (await offer.Store.Owner.GetFromJsonAsync<SellerOrderMetricsDto>("/api/v1/seller/orders/metrics?days=30"))!;
        metrics.TotalOrders.ShouldBe(1);
        metrics.ExpiredOrders.ShouldBe(1);
        metrics.CancellationRatePercent.ShouldBe(100.0);
    }

    [Fact]
    public async Task CA_MKT2_05_Arrependimento_apos_7_dias_ou_em_pedido_de_entrega_e_recusado()
    {
        // 1) Pedido de Lojas entregue há 8 dias -> arrependimento recusado (409 ordering.regret_window_closed).
        var offer = await CreateRetailStoreAsync("Mixer 3 em 1", "MIX-01", 9_900, stockOnHand: 5);
        var (consumer, _, orderId) = await PlaceAndPayRetailOrderAsync(offer, quantity: 1, pickup: true);
        await DeliverPickupOrderAsync(offer.Store, consumer, orderId);
        await BackdateDeliveredAtAsync(orderId, daysAgo: 8);

        var lateRegret = await RequestReturnRawAsync(consumer, orderId, new { reason = "regret" });
        lateRegret.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(lateRegret)).ShouldBe("ordering.regret_window_closed");

        // 2) Pedido de Entrega (restaurante) -> arrependimento recusado (409 ordering.return_not_eligible).
        var shop = await OrderingTests.Shop(api);
        var (deliveryConsumer, deliveryOrder, _) = await OrderingTests.Order100(api, shop, "cash_on_delivery");
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrderingDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE ordering.orders SET status = {"Delivered"}, finished_at = {DateTimeOffset.UtcNow} WHERE id = {deliveryOrder.Id}
                """);
        }

        var foodRegret = await RequestReturnRawAsync(deliveryConsumer, deliveryOrder.Id, new { reason = "regret" });
        foodRegret.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(foodRegret)).ShouldBe("ordering.return_not_eligible");
    }

    [Fact]
    public async Task CA_MKT2_06_Devolucao_por_defeito_com_foto_logistica_reversa_e_reposicao_de_estoque()
    {
        var offer = await CreateRetailStoreAsync("Ferro a Vapor", "FER-01", 11_000, stockOnHand: 5);
        var (consumer, checkout, orderId) = await PlaceAndPayRetailOrderAsync(offer, quantity: 2, pickup: true);
        await DeliverPickupOrderAsync(offer.Store, consumer, orderId);

        // Estoque após compra de 2 unidades: 3.
        (await offer.Store.Owner.GetFromJsonAsync<ProductDto>($"/api/v1/seller/catalog/products/{offer.ProductId}"))!
            .Variants.Single().StockOnHand.ShouldBe(3);

        // Abre devolução por defeito (fica em requested aguardando revisão da loja).
        var createdResp = await RequestReturnRawAsync(consumer, orderId, new
        {
            reason = "defect",
            logisticsMode = "store_pickup",
            description = "Botão de vapor não funciona desde o primeiro uso.",
        });
        createdResp.StatusCode.ShouldBe(HttpStatusCode.Created, await createdResp.Content.ReadAsStringAsync());
        var ret = (await createdResp.Content.ReadFromJsonAsync<ReturnDto>())!;
        ret.Status.ShouldBe("requested");
        ret.StoreReviewDeadline.ShouldNotBeNull();

        // Anexa foto e verifica acesso autenticado para consumidor e loja.
        var uploadResp = await consumer.PostAsync($"/api/v1/me/returns/{ret.Id}/photos", FilesTests.Upload(FilesTests.TinyPng(), "defeito.png"));
        uploadResp.StatusCode.ShouldBe(HttpStatusCode.OK, await uploadResp.Content.ReadAsStringAsync());
        var withPhoto = (await uploadResp.Content.ReadFromJsonAsync<ReturnDto>())!;
        var photo = withPhoto.Photos.ShouldHaveSingleItem();
        (await consumer.GetAsync(photo.Url)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await offer.Store.Owner.GetAsync(photo.Url)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Loja aprova com instruções de logística reversa.
        var approveResp = await offer.Store.Owner.PostAsJsonAsync($"/api/v1/seller/returns/{ret.Id}/approve", new
        {
            logisticsMode = "store_pickup",
            instructions = "Passaremos para coletar amanhã entre 14h e 17h.",
        });
        approveResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var approved = (await approveResp.Content.ReadFromJsonAsync<ReturnDto>())!;
        approved.Status.ShouldBe("approved");
        approved.ReverseInstructions.ShouldNotBeNull().ShouldContain("14h e 17h");

        // Loja confirma recebimento com restock = true -> reembolsa e repõe as 2 unidades no estoque (volta para 5).
        var confirmResp = await ConfirmReceiptRawAsync(offer.Store.Owner, ret.Id, restock: true);
        confirmResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var refunded = (await confirmResp.Content.ReadFromJsonAsync<ReturnDto>())!;
        refunded.Status.ShouldBe("refunded");
        refunded.Restocked.ShouldBeTrue();

        (await consumer.GetFromJsonAsync<CheckoutPaymentDto>($"/api/v1/me/checkouts/{checkout.CheckoutId}/payment"))!
            .Status.ShouldBe("refunded");
        (await offer.Store.Owner.GetFromJsonAsync<ProductDto>($"/api/v1/seller/catalog/products/{offer.ProductId}"))!
            .Variants.Single().StockOnHand.ShouldBe(5);
    }

    [Fact]
    public async Task CA_MKT2_07_Confirmacao_de_retirada_pickup_valida_codigo_e_conclui_entrega()
    {
        var offer = await CreateRetailStoreAsync("Chaleira Elétrica", "CHA-01", 7_900, stockOnHand: 5);
        var (consumer, _, orderId) = await PlaceAndPayRetailOrderAsync(offer, quantity: 1, pickup: true);
        (await offer.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{orderId}/accept", new { prepMinutes = 15 })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await offer.Store.Owner.PostAsync($"/api/v1/seller/orders/{orderId}/ready", null)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var code = (await consumer.GetFromJsonAsync<OrderDto>($"/api/v1/me/orders/{orderId}"))!.DeliveryCode!;
        var wrongCode = code == "0000" ? "9999" : "0000";

        var bad = await offer.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{orderId}/pickup-confirm", new { code = wrongCode });
        bad.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await TestMarket.CodeOf(bad)).ShouldBe("ordering.invalid_pickup_code");

        var ok = await offer.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{orderId}/pickup-confirm", new { code });
        ok.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ok.Content.ReadFromJsonAsync<SellerOrderDto>())!.Status.ShouldBe("delivered");
    }

    [Fact]
    public async Task CA_MKT2_08_Isolamento_de_devolucoes_e_fotos_entre_lojas_e_consumidores()
    {
        var offerA = await CreateRetailStoreAsync("Torradeira A", "TOR-A-01", 6_900, stockOnHand: 5);
        var storeB = await TestMarket.ApprovedStore(api);
        var (consumer1, _, orderId) = await PlaceAndPayRetailOrderAsync(offerA, quantity: 1, pickup: true);
        var consumer2 = await TestMarket.Consumer(api);
        await DeliverPickupOrderAsync(offerA.Store, consumer1, orderId);

        var ret = (await (await RequestReturnRawAsync(consumer1, orderId, new { reason = "regret" })).Content.ReadFromJsonAsync<ReturnDto>())!;
        var withPhoto = (await (await consumer1.PostAsync($"/api/v1/me/returns/{ret.Id}/photos", FilesTests.Upload(FilesTests.TinyPng(), "nota.png")))
            .Content.ReadFromJsonAsync<ReturnDto>())!;
        var photoUrl = withPhoto.Photos.Single().Url;

        // Loja B não acessa devolução nem foto da Loja A.
        (await storeB.Owner.GetAsync($"/api/v1/seller/returns/{ret.Id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ConfirmReceiptRawAsync(storeB.Owner, ret.Id)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await storeB.Owner.GetAsync(photoUrl)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Consumidor 2 não abre, não lê nem baixa foto da devolução do Consumidor 1.
        (await RequestReturnRawAsync(consumer2, orderId, new { reason = "regret" })).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await consumer2.GetAsync($"/api/v1/me/orders/{orderId}/return")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await consumer2.GetAsync(photoUrl)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
