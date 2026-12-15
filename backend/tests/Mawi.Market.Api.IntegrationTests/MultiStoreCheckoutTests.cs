using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Modules.Catalog.Application;
using Mawi.Market.Modules.Finance.Application;
using Mawi.Market.Modules.Finance.Domain;
using Mawi.Market.Modules.Ordering.Application;
using Mawi.Market.Modules.Payments.Application;
using Mawi.Market.Modules.Payments.Contracts;
using Mawi.Market.Modules.Payments.Infrastructure;
using Mawi.Market.Modules.Taxonomy.Application;
using Mawi.Market.SharedKernel.Time;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>SPEC-MKT-001 — carrinho multi-loja, pagamento único com split, retirada/entrega por loja e recusa parcial.</summary>
[Collection(ApiCollection.Name)]
public sealed class MultiStoreCheckoutTests(ApiFactory api)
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
            description = "Produto de teste multi-loja",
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

    private static async Task<MarketCartDto> PutMarketLineAsync(HttpClient consumer, RetailOffer offer, int quantity = 1)
    {
        var resp = await consumer.PutAsJsonAsync("/api/v1/me/market/cart/lines", new
        {
            productId = offer.ProductId,
            variantId = offer.VariantId,
            quantity,
        });
        resp.StatusCode.ShouldBe(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        return (await resp.Content.ReadFromJsonAsync<MarketCartDto>())!;
    }

    private static async Task<HttpResponseMessage> PlaceCheckoutRawAsync(HttpClient consumer, Guid? addressId, string paymentMethod = "pix")
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/me/checkouts")
        {
            Content = JsonContent.Create(new { addressId, paymentMethod }),
        };
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await consumer.SendAsync(req);
    }

    private static async Task<PlacedCheckoutDto> PlaceCheckoutAsync(HttpClient consumer, Guid? addressId, string paymentMethod = "pix")
    {
        var resp = await PlaceCheckoutRawAsync(consumer, addressId, paymentMethod);
        resp.StatusCode.ShouldBe(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        return (await resp.Content.ReadFromJsonAsync<PlacedCheckoutDto>())!;
    }

    private static async Task<CheckoutPaymentDto> StartCheckoutPaymentAsync(HttpClient consumer, Guid checkoutId, string? cardToken = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/me/checkouts/{checkoutId}/payment")
        {
            Content = JsonContent.Create(new { cardToken }),
        };
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var resp = await consumer.SendAsync(req);
        resp.StatusCode.ShouldBe(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        return (await resp.Content.ReadFromJsonAsync<CheckoutPaymentDto>())!;
    }

    private async Task<CheckoutPaymentDto> PayCheckoutPixAsync(HttpClient consumer, Guid checkoutId)
    {
        var payment = await StartCheckoutPaymentAsync(consumer, checkoutId);
        payment.Status.ShouldBe("pending");
        payment.PixCode.ShouldNotBeNullOrWhiteSpace();
        var payResp = await api.CreateClient().PostAsync($"/api/v1/dev/payments/{payment.Id}/pay", null);
        payResp.StatusCode.ShouldBe(HttpStatusCode.NoContent, await payResp.Content.ReadAsStringAsync());
        return (await consumer.GetFromJsonAsync<CheckoutPaymentDto>($"/api/v1/me/checkouts/{checkoutId}/payment"))!;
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
    public async Task CA_MKT_01_Carrinho_com_2_lojas_gera_2_pedidos_isolados_com_notificacao_e_financeiro()
    {
        var offerA = await CreateRetailStoreAsync("Garrafa Térmica A", "GAR-A-01", 6_000, stockOnHand: 8);
        var offerB = await CreateRetailStoreAsync("Panela Antiaderente B", "PAN-B-01", 9_400, stockOnHand: 5);
        var consumer = await TestMarket.Consumer(api);
        var addressId = await TestMarket.Address(consumer);

        await PutMarketLineAsync(consumer, offerA, quantity: 1);
        var cart = await PutMarketLineAsync(consumer, offerB, quantity: 1);
        cart.StoreCount.ShouldBe(2);
        cart.Groups.Count.ShouldBe(2);
        cart.SubtotalCents.ShouldBe(15_400);

        // Cotação multi-loja soma fretes por loja (600 + 600 = 1200).
        var quoteResp = await consumer.PostAsJsonAsync("/api/v1/me/market/checkout/quote", new { addressId });
        quoteResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var quote = (await quoteResp.Content.ReadFromJsonAsync<MarketCheckoutQuoteDto>())!;
        quote.CanPlace.ShouldBeTrue();
        quote.RequiresAddress.ShouldBeTrue();
        quote.DeliveryFeeCents.ShouldBe(1_200);
        quote.TotalCents.ShouldBe(16_600);
        quote.PaymentMethods.ShouldContain("pix");
        quote.PaymentMethods.ShouldContain("card");

        // Fecha pedido-pai -> 2 subpedidos em awaiting_payment; lojas ainda não veem antes do pagamento.
        var placed = await PlaceCheckoutAsync(consumer, addressId, "pix");
        placed.Orders.Count.ShouldBe(2);
        placed.TotalCents.ShouldBe(16_600);
        (await offerA.Store.Owner.GetFromJsonAsync<List<SellerOrderDto>>("/api/v1/seller/orders"))!.ShouldBeEmpty();
        (await offerB.Store.Owner.GetFromJsonAsync<List<SellerOrderDto>>("/api/v1/seller/orders"))!.ShouldBeEmpty();

        // Pagamento único via Pix confirma os dois subpedidos juntos.
        var paid = await PayCheckoutPixAsync(consumer, placed.CheckoutId);
        paid.Status.ShouldBe("captured");
        paid.TotalAmountCents.ShouldBe(16_600);
        paid.RefundedCents.ShouldBe(0);
        paid.Orders.Count.ShouldBe(2);
        paid.Orders.All(p => p.Status == "captured").ShouldBeTrue();

        var detail = (await consumer.GetFromJsonAsync<CheckoutDetailDto>($"/api/v1/me/checkouts/{placed.CheckoutId}"))!;
        detail.Orders.Count.ShouldBe(2);
        detail.Orders.All(o => o.Status == "awaiting_acceptance" && o.CheckoutId == placed.CheckoutId).ShouldBeTrue();

        // Cada loja vê exclusivamente seu subpedido.
        var ordersA = (await offerA.Store.Owner.GetFromJsonAsync<List<SellerOrderDto>>("/api/v1/seller/orders"))!;
        var ordersB = (await offerB.Store.Owner.GetFromJsonAsync<List<SellerOrderDto>>("/api/v1/seller/orders"))!;
        ordersA.ShouldHaveSingleItem().TotalCents.ShouldBe(6_600);
        ordersB.ShouldHaveSingleItem().TotalCents.ShouldBe(10_000);

        // Estoque confirmado nas duas lojas.
        var prodA = (await offerA.Store.Owner.GetFromJsonAsync<ProductDto>($"/api/v1/seller/catalog/products/{offerA.ProductId}"))!;
        var prodB = (await offerB.Store.Owner.GetFromJsonAsync<ProductDto>($"/api/v1/seller/catalog/products/{offerB.ProductId}"))!;
        prodA.Variants.Single().StockOnHand.ShouldBe(7);
        prodA.Variants.Single().StockReserved.ShouldBe(0);
        prodB.Variants.Single().StockOnHand.ShouldBe(4);
        prodB.Variants.Single().StockReserved.ShouldBe(0);

        // Financeiro separado por loja após drenar o outbox de pagamentos.
        await DrainPaymentsOutboxAsync();
        var month = CurrentMonth();
        var stmtA = (await offerA.Store.Owner.GetFromJsonAsync<SellerStatementDto>($"/api/v1/seller/finance/statement?month={month}"))!;
        var stmtB = (await offerB.Store.Owner.GetFromJsonAsync<SellerStatementDto>($"/api/v1/seller/finance/statement?month={month}"))!;
        stmtA.Summary.GrossCents.ShouldBe(6_600);
        stmtA.Summary.CommissionCents.ShouldBe(660);
        stmtA.Summary.OnlineNetCents.ShouldBe(5_940);
        stmtB.Summary.GrossCents.ShouldBe(10_000);
        stmtB.Summary.CommissionCents.ShouldBe(1_000);
        stmtB.Summary.OnlineNetCents.ShouldBe(9_000);
    }

    [Fact]
    public async Task CA_MKT_02_Recusa_da_loja_A_estorna_apenas_sua_parte_e_mantem_loja_B_intacta()
    {
        var offerA = await CreateRetailStoreAsync("Jogo de Xícaras A", "XIC-A-01", 5_400, stockOnHand: 6);
        var offerB = await CreateRetailStoreAsync("Cafeteira Elétrica B", "CAF-B-01", 11_400, stockOnHand: 4);
        var consumer = await TestMarket.Consumer(api);
        var addressId = await TestMarket.Address(consumer);

        await PutMarketLineAsync(consumer, offerA, quantity: 1);
        await PutMarketLineAsync(consumer, offerB, quantity: 1);
        var placed = await PlaceCheckoutAsync(consumer, addressId, "pix");
        await PayCheckoutPixAsync(consumer, placed.CheckoutId);
        await DrainPaymentsOutboxAsync();

        var orderA = placed.Orders.Single(o => o.SellerId == offerA.Store.SellerId);
        var orderB = placed.Orders.Single(o => o.SellerId == offerB.Store.SellerId);

        // Loja A recusa; Loja B aceita.
        (await offerA.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{orderA.OrderId}/reject", new { reason = "Última peça avariada" }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await offerB.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{orderB.OrderId}/accept", new { prepMinutes = 30 }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        // Estorno parcial somente do valor da loja A (5400 + 600 = 6000); loja B (12000) intacta.
        var charge = (await consumer.GetFromJsonAsync<CheckoutPaymentDto>($"/api/v1/me/checkouts/{placed.CheckoutId}/payment"))!;
        charge.Status.ShouldBe("partially_refunded");
        charge.TotalAmountCents.ShouldBe(18_000);
        charge.RefundedCents.ShouldBe(6_000);
        charge.Orders.Single(p => p.OrderId == orderA.OrderId).Status.ShouldBe("refunded");
        charge.Orders.Single(p => p.OrderId == orderA.OrderId).RefundedCents.ShouldBe(6_000);
        charge.Orders.Single(p => p.OrderId == orderB.OrderId).Status.ShouldBe("captured");
        charge.Orders.Single(p => p.OrderId == orderB.OrderId).RefundedCents.ShouldBe(0);

        var detail = (await consumer.GetFromJsonAsync<CheckoutDetailDto>($"/api/v1/me/checkouts/{placed.CheckoutId}"))!;
        detail.Orders.Single(o => o.Id == orderA.OrderId).Status.ShouldBe("rejected");
        detail.Orders.Single(o => o.Id == orderB.OrderId).Status.ShouldBe("accepted");

        // Estoque da loja A foi devolvido; estoque da loja B continua baixado.
        var prodA = (await offerA.Store.Owner.GetFromJsonAsync<ProductDto>($"/api/v1/seller/catalog/products/{offerA.ProductId}"))!;
        var prodB = (await offerB.Store.Owner.GetFromJsonAsync<ProductDto>($"/api/v1/seller/catalog/products/{offerB.ProductId}"))!;
        prodA.Variants.Single().StockOnHand.ShouldBe(6);
        prodB.Variants.Single().StockOnHand.ShouldBe(3);

        // Financeiro: loja A zera após estorno; loja B mantém seu líquido.
        await DrainPaymentsOutboxAsync();
        var month = CurrentMonth();
        var stmtA = (await offerA.Store.Owner.GetFromJsonAsync<SellerStatementDto>($"/api/v1/seller/finance/statement?month={month}"))!;
        var stmtB = (await offerB.Store.Owner.GetFromJsonAsync<SellerStatementDto>($"/api/v1/seller/finance/statement?month={month}"))!;
        stmtA.Summary.OnlineNetCents.ShouldBe(0);
        stmtA.Entries.ShouldContain(e => e.Kind == "order_refund");
        stmtB.Summary.OnlineNetCents.ShouldBe(10_800);
    }

    [Fact]
    public async Task CA_MKT1_03_Entrega_e_retirada_por_loja_calculam_frete_independente()
    {
        var offerA = await CreateRetailStoreAsync("Faqueiro 24 peças", "FAQ-A-01", 7_500, stockOnHand: 5);
        var offerB = await CreateRetailStoreAsync("Toalha de Mesa", "TOA-B-01", 4_500, stockOnHand: 5);
        var consumer = await TestMarket.Consumer(api);
        var addressId = await TestMarket.Address(consumer);

        await PutMarketLineAsync(consumer, offerA, quantity: 1);
        await PutMarketLineAsync(consumer, offerB, quantity: 1);

        // Loja B em retirada na loja; Loja A continua em entrega.
        var setPickupB = await consumer.PutAsJsonAsync($"/api/v1/me/market/cart/stores/{offerB.Store.SellerId}/fulfillment", new { fulfillmentMode = "pickup" });
        setPickupB.StatusCode.ShouldBe(HttpStatusCode.OK);

        var mixedQuote = (await (await consumer.PostAsJsonAsync("/api/v1/me/market/checkout/quote", new { addressId }))
            .Content.ReadFromJsonAsync<MarketCheckoutQuoteDto>())!;
        mixedQuote.CanPlace.ShouldBeTrue();
        mixedQuote.RequiresAddress.ShouldBeTrue();
        mixedQuote.DeliveryFeeCents.ShouldBe(600);
        mixedQuote.Groups.Single(g => g.SellerId == offerA.Store.SellerId).DeliveryFeeCents.ShouldBe(600);
        mixedQuote.Groups.Single(g => g.SellerId == offerB.Store.SellerId).DeliveryFeeCents.ShouldBe(0);
        mixedQuote.Groups.Single(g => g.SellerId == offerB.Store.SellerId).RequiresCode.ShouldBeTrue();

        // Agora coloca Loja A em retirada também -> endereço torna-se opcional e frete é zero.
        (await consumer.PutAsJsonAsync($"/api/v1/me/market/cart/stores/{offerA.Store.SellerId}/fulfillment", new { fulfillmentMode = "pickup" }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        var pickupQuote = (await (await consumer.PostAsJsonAsync("/api/v1/me/market/checkout/quote", new { addressId = (Guid?)null }))
            .Content.ReadFromJsonAsync<MarketCheckoutQuoteDto>())!;
        pickupQuote.CanPlace.ShouldBeTrue();
        pickupQuote.RequiresAddress.ShouldBeFalse();
        pickupQuote.DeliveryFeeCents.ShouldBe(0);
        pickupQuote.TotalCents.ShouldBe(12_000);

        // Fecha sem endereço e paga no cartão aprovado -> confirma instantaneamente com código de retirada de 4 dígitos.
        var placed = await PlaceCheckoutAsync(consumer, addressId: null, paymentMethod: "card");
        var paid = await StartCheckoutPaymentAsync(consumer, placed.CheckoutId, cardToken: "tok_approved");
        paid.Status.ShouldBe("captured");

        var detail = (await consumer.GetFromJsonAsync<CheckoutDetailDto>($"/api/v1/me/checkouts/{placed.CheckoutId}"))!;
        detail.Orders.Count.ShouldBe(2);
        detail.Orders.All(o => o.FulfillmentMode == "pickup" && o.Status == "awaiting_acceptance" && o.DeliveryCode is { Length: 4 }).ShouldBeTrue();
    }

    [Fact]
    public async Task CA_MKT1_04_Falta_de_estoque_na_segunda_loja_faz_rollback_da_reserva_da_primeira()
    {
        var offerA = await CreateRetailStoreAsync("Mochila Escolar A", "MOC-A-01", 8_900, stockOnHand: 5);
        var offerB = await CreateRetailStoreAsync("Estojo Único B", "EST-B-01", 2_900, stockOnHand: 1);
        var consumer1 = await TestMarket.Consumer(api);
        var consumer2 = await TestMarket.Consumer(api);
        var addr1 = await TestMarket.Address(consumer1);
        var addr2 = await TestMarket.Address(consumer2);

        // Consumidor 1 monta carrinho com 2 unidades da loja A e a última unidade da loja B.
        await PutMarketLineAsync(consumer1, offerA, quantity: 2);
        await PutMarketLineAsync(consumer1, offerB, quantity: 1);

        // Consumidor 2 fecha primeiro a última unidade da loja B.
        await PutMarketLineAsync(consumer2, offerB, quantity: 1);
        await PlaceCheckoutAsync(consumer2, addr2, "pix");

        // Consumidor 1 tenta fechar -> falha por falta de estoque na loja B.
        var failed = await PlaceCheckoutRawAsync(consumer1, addr1, "pix");
        failed.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(failed)).ShouldBe("catalog.out_of_stock");

        // Reserva da loja A foi revertida integralmente (5 disponíveis, 0 reservados) e o carrinho não foi limpo.
        var prodA = (await offerA.Store.Owner.GetFromJsonAsync<ProductDto>($"/api/v1/seller/catalog/products/{offerA.ProductId}"))!;
        prodA.Variants.Single().StockOnHand.ShouldBe(5);
        prodA.Variants.Single().StockReserved.ShouldBe(0);
        prodA.Variants.Single().AvailableStock.ShouldBe(5);

        var cart = (await consumer1.GetFromJsonAsync<MarketCartDto>("/api/v1/me/market/cart"))!;
        cart.StoreCount.ShouldBe(2);
    }

    [Fact]
    public async Task CA_MKT1_05_Expiracao_do_Pix_unico_cancela_todos_subpedidos_e_libera_estoques()
    {
        var offerA = await CreateRetailStoreAsync("Batedeira A", "BAT-A-01", 12_900, stockOnHand: 5);
        var offerB = await CreateRetailStoreAsync("Liquidificador B", "LIQ-B-01", 9_900, stockOnHand: 5);
        var consumer = await TestMarket.Consumer(api);
        var addressId = await TestMarket.Address(consumer);

        await PutMarketLineAsync(consumer, offerA, quantity: 2);
        await PutMarketLineAsync(consumer, offerB, quantity: 2);
        var placed = await PlaceCheckoutAsync(consumer, addressId, "pix");
        var payment = await StartCheckoutPaymentAsync(consumer, placed.CheckoutId);

        // Antes do vencimento, 2 unidades reservadas em cada loja.
        (await offerA.Store.Owner.GetFromJsonAsync<ProductDto>($"/api/v1/seller/catalog/products/{offerA.ProductId}"))!
            .Variants.Single().StockReserved.ShouldBe(2);
        (await offerB.Store.Owner.GetFromJsonAsync<ProductDto>($"/api/v1/seller/catalog/products/{offerB.ProductId}"))!
            .Variants.Single().StockReserved.ShouldBe(2);

        // Avança o relógio além do vencimento do Pix e executa rotina de expiração.
        await using var host = api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IClock>(new FixedClock(payment.ExpiresAt!.Value.AddMinutes(1)))));
        var gateway = host.Services.GetRequiredService<SimulatedGateway>();
        await gateway.CreateMultiPixAsync(payment.Id, payment.TotalAmountCents, [], payment.ExpiresAt!.Value, CancellationToken.None);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new ProcessPaymentExpirationsCommand())).Value.ShouldBeGreaterThanOrEqualTo(1);
        }

        // Cobrança expirou, todos os subpedidos foram cancelados e os estoques foram liberados.
        (await consumer.GetFromJsonAsync<CheckoutPaymentDto>($"/api/v1/me/checkouts/{placed.CheckoutId}/payment"))!
            .Status.ShouldBe("expired");
        var detail = (await consumer.GetFromJsonAsync<CheckoutDetailDto>($"/api/v1/me/checkouts/{placed.CheckoutId}"))!;
        detail.Orders.All(o => o.Status == "cancelled").ShouldBeTrue();

        (await offerA.Store.Owner.GetFromJsonAsync<ProductDto>($"/api/v1/seller/catalog/products/{offerA.ProductId}"))!
            .Variants.Single().AvailableStock.ShouldBe(5);
        (await offerB.Store.Owner.GetFromJsonAsync<ProductDto>($"/api/v1/seller/catalog/products/{offerB.ProductId}"))!
            .Variants.Single().AvailableStock.ShouldBe(5);
    }

    [Fact]
    public async Task CA_MKT1_06_Isolamento_entre_lojas_e_consumidores_no_mesmo_checkout()
    {
        var offerA = await CreateRetailStoreAsync("Luminária A", "LUM-A-01", 6_500, stockOnHand: 5);
        var offerB = await CreateRetailStoreAsync("Relógio B", "REL-B-01", 7_500, stockOnHand: 5);
        var consumer1 = await TestMarket.Consumer(api);
        var consumer2 = await TestMarket.Consumer(api);
        var addressId = await TestMarket.Address(consumer1);

        await PutMarketLineAsync(consumer1, offerA, quantity: 1);
        await PutMarketLineAsync(consumer1, offerB, quantity: 1);
        var placed = await PlaceCheckoutAsync(consumer1, addressId, "pix");
        await PayCheckoutPixAsync(consumer1, placed.CheckoutId);

        var orderA = placed.Orders.Single(o => o.SellerId == offerA.Store.SellerId).OrderId;
        var orderB = placed.Orders.Single(o => o.SellerId == offerB.Store.SellerId).OrderId;

        // Loja A não lê nem opera subpedido da Loja B (e vice-versa).
        (await offerA.Store.Owner.GetAsync($"/api/v1/seller/orders/{orderB}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await offerB.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{orderA}/reject", new { reason = "Tentativa indevida" }))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Consumidor 2 não lê nem paga o checkout do Consumidor 1.
        (await consumer2.GetAsync($"/api/v1/me/checkouts/{placed.CheckoutId}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await consumer2.GetAsync($"/api/v1/me/checkouts/{placed.CheckoutId}/payment")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var payAttempt = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/me/checkouts/{placed.CheckoutId}/payment")
        {
            Content = JsonContent.Create(new { }),
        };
        payAttempt.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await consumer2.SendAsync(payAttempt)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
