using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Catalog.Application;
using Mawi.Market.Modules.Ordering.Application;
using Mawi.Market.Modules.Payments.Application;
using Mawi.Market.Modules.Payments.Infrastructure;
using Mawi.Market.Modules.Sellers.Application;
using Mawi.Market.SharedKernel.Time;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>Loja de pizza pronta para vender: dois sabores meio a meio, borda (0 a 1) e área de 3 km.</summary>
internal sealed record PizzaShop(TestStore Store, Guid Calabresa, Guid Marguerita, Guid Refri, Guid Borda, Guid Catupiry, Guid Cheddar);

/// <summary>SPEC-ORD-001 (carrinho, checkout, pedido) e SPEC-PAY-001 (Pix, cartão, split, estorno, webhook).</summary>
[Collection(ApiCollection.Name)]
public sealed class OrderingTests(ApiFactory api)
{
    internal static async Task<PizzaShop> Shop(ApiFactory api)
    {
        var store = await TestMarket.ApprovedStore(api);
        var owner = store.Owner;
        var group = await owner.PostAsJsonAsync("/api/v1/seller/catalog/option-groups", new
        {
            name = "Borda", min = 0, max = 1,
            options = new[] { new { id = (Guid?)null, name = "Catupiry", priceCents = 800L, priceBySize = (object?)null, active = true }, new { id = (Guid?)null, name = "Cheddar", priceCents = 800L, priceBySize = (object?)null, active = true } },
        });
        group.StatusCode.ShouldBe(HttpStatusCode.Created);
        var borda = (await group.Content.ReadFromJsonAsync<OptionGroupDto>())!;
        var pizzas = await TestMarket.Section(owner, "Pizzas");
        var pizza = await TestMarket.CategoryId(api, "Pizza");
        var calabresa = await TestMarket.Item(owner, pizzas, pizza, "Calabresa", 3000, groups: [borda.Id], halfAndHalf: true);
        var marguerita = await TestMarket.Item(owner, pizzas, pizza, "Marguerita", 6400, groups: [borda.Id], halfAndHalf: true);
        var refri = await TestMarket.Item(owner, await TestMarket.Section(owner, "Bebidas"), await TestMarket.CategoryId(api, "Lanches"), "Refrigerante", 700);
        return new PizzaShop(store, calabresa, marguerita, refri, borda.Id, borda.Options[0].Id!.Value, borda.Options[1].Id!.Value);
    }

    internal static async Task<HttpResponseMessage> Put(HttpClient consumer, Guid item, int quantity = 1, Guid? second = null, Guid[]? options = null, bool replace = false) =>
        await consumer.PutAsJsonAsync("/api/v1/me/cart/lines", new { itemId = item, quantity, secondFlavorId = second, optionIds = options ?? [], replaceCart = replace });

    internal static async Task<PlacedOrderDto> Place(HttpClient consumer, Guid address, string method, string? key = null, long? expected = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/me/orders") { Content = JsonContent.Create(new { addressId = address, paymentMethod = method, expectedTotalCents = expected }) };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        var response = await consumer.SendAsync(request);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<PlacedOrderDto>())!;
    }

    /// <summary>Pedido de R$ 100 (Calabresa 30 + Marguerita 64 + entrega 6) feito por um consumidor novo.</summary>
    internal static async Task<(HttpClient Consumer, PlacedOrderDto Order, Guid Address)> Order100(ApiFactory api, PizzaShop shop, string method)
    {
        var consumer = await TestMarket.Consumer(api);
        (await Put(consumer, shop.Calabresa)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Put(consumer, shop.Marguerita)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var address = await TestMarket.Address(consumer);
        var order = await Place(consumer, address, method);
        order.TotalCents.ShouldBe(10_000);
        return (consumer, order, address);
    }

    internal static async Task<PaymentDto> PayPix(ApiFactory api, HttpClient consumer, Guid orderId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/me/orders/{orderId}/payment") { Content = JsonContent.Create(new { }) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var started = await consumer.SendAsync(request);
        started.StatusCode.ShouldBe(HttpStatusCode.Created);
        var payment = (await started.Content.ReadFromJsonAsync<PaymentDto>())!;
        payment.PixCode.ShouldNotBeNullOrEmpty();
        (await api.CreateClient().PostAsync($"/api/v1/dev/payments/{payment.Id}/pay", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        return payment;
    }

    private static async Task<OrderDto> MyOrder(HttpClient consumer, Guid id) => (await consumer.GetFromJsonAsync<OrderDto>($"/api/v1/me/orders/{id}"))!;

    private async Task<TimeoutsResultDto> TimeoutsAt(DateTimeOffset now)
    {
        await using var host = api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IClock>(new FixedClock(now))));
        await using var scope = host.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new ProcessOrderTimeoutsCommand());
        return result.Value;
    }

    [Fact]
    public async Task Pedidos_simultaneos_na_mesma_loja_nao_repetem_numero()
    {
        var shop = await Shop(api);
        var buyers = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            var consumer = await TestMarket.Consumer(api);
            var address = await TestMarket.Address(consumer);
            (await Put(consumer, shop.Calabresa)).StatusCode.ShouldBe(HttpStatusCode.OK);
            (await Put(consumer, shop.Marguerita)).StatusCode.ShouldBe(HttpStatusCode.OK);
            return (consumer, address);
        }));

        var placed = await Task.WhenAll(buyers.Select(b => Place(b.consumer, b.address, "cash_on_delivery")));
        placed.Select(o => o.Number).Distinct().Count().ShouldBe(8);
    }

    [Fact]
    public async Task CA_ORD_01_Combinacao_de_sabores_ou_complementos_invalida_e_recusada()
    {
        var shop = await Shop(api);
        var consumer = await TestMarket.Consumer(api);

        // Meio a meio só entre sabores da mesma seção que aceitam: refrigerante como "segundo sabor" é recusado.
        (await TestMarket.CodeOf(await Put(consumer, shop.Calabresa, second: shop.Refri))).ShouldBe("catalog.flavors_invalid");
        // Borda aceita no máximo 1.
        (await TestMarket.CodeOf(await Put(consumer, shop.Calabresa, options: [shop.Catupiry, shop.Cheddar]))).ShouldBe("catalog.options_out_of_range");

        var half = await Put(consumer, shop.Calabresa, second: shop.Marguerita, options: [shop.Catupiry]);
        half.StatusCode.ShouldBe(HttpStatusCode.OK);
        var cart = (await half.Content.ReadFromJsonAsync<CartDto>())!;
        cart.Lines.Single().UnitPriceCents.ShouldBe(6400 + 800); // RN-CAT-09: o maior preço + borda
        (await consumer.GetFromJsonAsync<List<OrderDto>>("/api/v1/me/orders"))!.ShouldBeEmpty();
    }

    [Fact]
    public async Task CA_ORD_02_Preco_alterado_depois_do_carrinho_vale_o_preco_atual()
    {
        var shop = await Shop(api);
        var consumer = await TestMarket.Consumer(api);
        (await Put(consumer, shop.Refri, quantity: 2)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var address = await TestMarket.Address(consumer);
        var quote = (await (await consumer.PostAsJsonAsync("/api/v1/me/checkout/quote", new { addressId = address })).Content.ReadFromJsonAsync<CheckoutQuoteDto>())!;
        quote.TotalCents.ShouldBe(2 * 700 + 600);

        var item = (await shop.Store.Owner.GetFromJsonAsync<SellerMenuDto>("/api/v1/seller/catalog/menu"))!.Items.Single(i => i.Id == shop.Refri);
        (await shop.Store.Owner.PatchAsJsonAsync($"/api/v1/seller/catalog/items/{shop.Refri}", new
        {
            sectionId = item.SectionId, categoryId = item.CategoryId, name = item.Name, description = item.Description, priceCents = 900L,
            sizes = Array.Empty<object>(), optionGroupIds = Array.Empty<Guid>(), attributes = new { }, availableFrom = (string?)null, availableTo = (string?)null, allowsHalfAndHalf = false,
        })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var placed = await Place(consumer, address, "cash_on_delivery", expected: quote.TotalCents);
        placed.TotalCents.ShouldBe(2 * 900 + 600);
        placed.PriceChanged.ShouldBeTrue();
        (await MyOrder(consumer, placed.Id)).Lines.Single().UnitPriceCents.ShouldBe(900);
    }

    [Fact]
    public async Task CA_ORD_03_Pedido_pago_sem_aceite_em_8_min_expira_e_e_estornado()
    {
        var shop = await Shop(api);
        var (consumer, order, _) = await Order100(api, shop, "pix");
        await PayPix(api, consumer, order.Id);
        var paid = await MyOrder(consumer, order.Id);
        paid.Status.ShouldBe("awaiting_acceptance");

        await TimeoutsAt(paid.AcceptDeadline!.Value.AddSeconds(-5));
        (await MyOrder(consumer, order.Id)).Status.ShouldBe("awaiting_acceptance");
        (await TimeoutsAt(paid.AcceptDeadline!.Value.AddSeconds(1))).Expired.ShouldBeGreaterThanOrEqualTo(1);

        var expired = await MyOrder(consumer, order.Id);
        expired.Status.ShouldBe("expired");
        var payment = (await consumer.GetFromJsonAsync<PaymentDto>($"/api/v1/me/orders/{order.Id}/payment"))!;
        payment.Status.ShouldBe("refunded");
        payment.RefundedCents.ShouldBe(10_000);
    }

    [Fact]
    public async Task RN_ORD_06_Tres_expiracoes_no_dia_pausam_a_loja()
    {
        var shop = await Shop(api);
        DateTimeOffset deadline = default;
        for (var i = 0; i < 3; i++)
        {
            var (consumer, order, _) = await Order100(api, shop, "cash_on_delivery");
            deadline = (await MyOrder(consumer, order.Id)).AcceptDeadline!.Value;
        }

        await TimeoutsAt(deadline.AddMinutes(1));
        var status = (await api.CreateClient().GetFromJsonAsync<PublicSellerDto>($"/api/v1/public/sellers/{shop.Store.Slug}"))!.Status;
        status.State.ShouldBe("paused");
    }

    [Fact]
    public async Task CA_ORD_04_Endereco_fora_da_area_e_recusado()
    {
        var shop = await Shop(api);
        var consumer = await TestMarket.Consumer(api);
        (await Put(consumer, shop.Refri)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var far = await TestMarket.Address(consumer, TestMarket.FarLat, TestMarket.FarLng);

        var quote = await consumer.PostAsJsonAsync("/api/v1/me/checkout/quote", new { addressId = far });
        (await TestMarket.CodeOf(quote)).ShouldBe("geo.out_of_area");
    }

    [Fact]
    public async Task CA_ORD_05_Depois_do_aceite_o_consumidor_nao_cancela_sozinho()
    {
        var shop = await Shop(api);
        var (consumer, order, _) = await Order100(api, shop, "cash_on_delivery");
        var accepted = await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/accept", new { prepMinutes = 20 });
        accepted.StatusCode.ShouldBe(HttpStatusCode.OK);

        var cancel = await consumer.PostAsJsonAsync($"/api/v1/me/orders/{order.Id}/cancel", new { reason = "Desisti" });
        cancel.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(cancel)).ShouldBe("ordering.cancel_requires_store");

        // Antes do aceite cancela sem custo (RN-ORD-07).
        var (other, second, _) = await Order100(api, shop, "cash_on_delivery");
        (await (await other.PostAsJsonAsync($"/api/v1/me/orders/{second.Id}/cancel", new { reason = "Desisti" })).Content.ReadFromJsonAsync<OrderDto>())!.Status.ShouldBe("cancelled");
    }

    [Fact]
    public async Task CA_ORD_06_Mesma_Idempotency_Key_cria_um_unico_pedido()
    {
        var shop = await Shop(api);
        var consumer = await TestMarket.Consumer(api);
        (await Put(consumer, shop.Calabresa)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var address = await TestMarket.Address(consumer);
        var key = Guid.NewGuid().ToString();

        var first = await Place(consumer, address, "cash_on_delivery", key);
        var again = await Place(consumer, address, "cash_on_delivery", key);

        again.Id.ShouldBe(first.Id);
        (await consumer.GetFromJsonAsync<List<OrderDto>>("/api/v1/me/orders"))!.Count.ShouldBe(1);
    }

    [Fact]
    public async Task CA_ORD_07_Loja_nao_ve_nem_aceita_pedido_de_outra_loja()
    {
        var shop = await Shop(api);
        var other = await TestMarket.ApprovedStore(api);
        var (_, order, _) = await Order100(api, shop, "cash_on_delivery");

        (await other.Owner.GetAsync($"/api/v1/seller/orders/{order.Id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/accept", new { })).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.Owner.GetFromJsonAsync<List<SellerOrderDto>>("/api/v1/seller/orders"))!.ShouldBeEmpty();

        // Outro consumidor também não vê.
        var stranger = await TestMarket.Consumer(api);
        (await stranger.GetAsync($"/api/v1/me/orders/{order.Id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await shop.Store.Owner.GetFromJsonAsync<List<SellerOrderDto>>("/api/v1/seller/orders"))!.ShouldHaveSingleItem().Number.ShouldBe(order.Number);
    }

    [Fact]
    public async Task RN_ORD_05_Fluxo_da_loja_e_papeis()
    {
        var shop = await Shop(api);
        var (consumer, order, _) = await Order100(api, shop, "cash_on_delivery");
        var (kitchen, _) = await TestMarket.Member(api, shop.Store, "kitchen");

        (await kitchen.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/accept", new { })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/accept", new { })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await kitchen.PostAsync($"/api/v1/seller/orders/{order.Id}/preparing", null)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var ready = (await (await kitchen.PostAsync($"/api/v1/seller/orders/{order.Id}/ready", null)).Content.ReadFromJsonAsync<SellerOrderDto>())!;
        ready.Status.ShouldBe("ready");
        ready.PrepMinutes.ShouldBe(30);
        ready.RequiresDeliveryCode.ShouldBeTrue(); // R$ 100 (RN-DLV-07)

        var mine = await MyOrder(consumer, order.Id);
        mine.DeliveryCode.ShouldNotBeNull().Length.ShouldBe(4);
        mine.History.Select(h => h.Action).ShouldBe(["placed", "accepted", "preparing", "ready"]);
    }

    [Fact]
    public async Task RN_DLV_06_Troca_sem_resposta_remove_o_item_com_estorno()
    {
        var shop = await Shop(api);
        var (consumer, order, _) = await Order100(api, shop, "pix");
        await PayPix(api, consumer, order.Id);
        (await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/accept", new { })).StatusCode.ShouldBe(HttpStatusCode.OK);
        var line = (await MyOrder(consumer, order.Id)).Lines.Single(l => l.Name == "Marguerita");

        var proposed = await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/lines/{line.Id}/substitution", new { itemId = shop.Calabresa });
        proposed.StatusCode.ShouldBe(HttpStatusCode.OK);
        var pending = (await MyOrder(consumer, order.Id)).Substitution!;
        pending.ReplacementName.ShouldBe("Calabresa");

        (await TimeoutsAt(pending.ExpiresAt.AddSeconds(1))).SubstitutionsResolved.ShouldBeGreaterThanOrEqualTo(1);
        var after = await MyOrder(consumer, order.Id);
        after.Lines.Single(l => l.Id == line.Id).Removed.ShouldBeTrue();
        after.TotalCents.ShouldBe(3000 + 600);
        (await consumer.GetFromJsonAsync<PaymentDto>($"/api/v1/me/orders/{order.Id}/payment"))!.RefundedCents.ShouldBe(6400);
    }

    [Fact]
    public async Task RN_DLV_06_Troca_aceita_cobra_no_maximo_o_preco_original()
    {
        var shop = await Shop(api);
        var (consumer, order, _) = await Order100(api, shop, "cash_on_delivery");
        (await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/accept", new { })).StatusCode.ShouldBe(HttpStatusCode.OK);
        var line = (await MyOrder(consumer, order.Id)).Lines.Single(l => l.Name == "Marguerita");
        (await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/lines/{line.Id}/substitution", new { itemId = shop.Calabresa })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var answered = (await (await consumer.PostAsJsonAsync($"/api/v1/me/orders/{order.Id}/substitution", new { accept = true })).Content.ReadFromJsonAsync<OrderDto>())!;
        answered.Lines.Single(l => l.Id == line.Id).Name.ShouldBe("Calabresa");
        answered.TotalCents.ShouldBe(3000 + 3000 + 600);
        answered.Substitution.ShouldBeNull();
    }

    [Fact]
    public async Task RN_ORD_04_Loja_pausada_nao_recebe_pedido()
    {
        var shop = await Shop(api);
        var consumer = await TestMarket.Consumer(api);
        (await Put(consumer, shop.Refri)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var address = await TestMarket.Address(consumer);
        (await shop.Store.Owner.PostAsJsonAsync("/api/v1/seller/pause", new { minutes = 15 })).StatusCode.ShouldBe(HttpStatusCode.OK);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/me/orders") { Content = JsonContent.Create(new { addressId = address, paymentMethod = "pix" }) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await TestMarket.CodeOf(await consumer.SendAsync(request))).ShouldBe("ordering.store_closed");
    }

    [Fact]
    public async Task RN_ORD_01_Carrinho_de_uma_loja_por_vez()
    {
        var first = await Shop(api);
        var second = await Shop(api);
        var consumer = await TestMarket.Consumer(api);
        (await Put(consumer, first.Refri)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var conflict = await Put(consumer, second.Refri);
        conflict.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(conflict)).ShouldBe("ordering.cart_other_store");

        var replaced = (await (await Put(consumer, second.Refri, replace: true)).Content.ReadFromJsonAsync<CartDto>())!;
        replaced.SellerId.ShouldBe(second.Store.SellerId);
        replaced.Lines.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task RN_ORD_09_Item_com_idade_minima_exige_data_de_nascimento()
    {
        var store = await TestMarket.ApprovedStore(api);
        var operatorClient = TestMarket.WithPermissions(api, Mawi.Market.Modules.Taxonomy.Contracts.TaxonomyPermissions.Manage);
        var category = await TestMarket.CategoryId(api, "Doces");
        // Categoria de teste com 18+ (simula bebida, que só abre na F7).
        var created = await operatorClient.PostAsJsonAsync("/api/v1/admin/categories", new { vertical = "delivery", parentId = category, name = $"Licor {Guid.NewGuid():N}"[..20], slug = (string?)null, icon = (string?)null, rules = new { requiredLicenses = Array.Empty<string>(), minimumAge = 18, prohibited = false, saleFrom = (string?)null, saleTo = (string?)null } });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var categoryId = (await created.Content.ReadFromJsonAsync<Mawi.Market.Modules.Taxonomy.Application.AdminCategoryRefDto>())!.Id;
        var item = await TestMarket.Item(store.Owner, await TestMarket.Section(store.Owner, "Doces"), categoryId, "Bombom de licor", 1500);

        var consumer = await TestMarket.Consumer(api);
        (await Put(consumer, item)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var address = await TestMarket.Address(consumer);
        (await TestMarket.CodeOf(await consumer.PostAsJsonAsync("/api/v1/me/checkout/quote", new { addressId = address }))).ShouldBe("ordering.age_required");

        (await consumer.PatchAsJsonAsync("/api/v1/me", new { birthDate = "2010-01-01" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await TestMarket.CodeOf(await consumer.PostAsJsonAsync("/api/v1/me/checkout/quote", new { addressId = address }))).ShouldBe("ordering.underage");

        (await consumer.PatchAsJsonAsync("/api/v1/me", new { birthDate = "1990-01-01" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var quote = (await (await consumer.PostAsJsonAsync("/api/v1/me/checkout/quote", new { addressId = address })).Content.ReadFromJsonAsync<CheckoutQuoteDto>())!;
        quote.RequiresDeliveryCode.ShouldBeTrue(); // RN-DLV-07: sempre em 18+
    }

    [Fact]
    public async Task CA_PAY_01_Pix_confirmado_vai_para_a_loja_com_split()
    {
        var shop = await Shop(api);
        var (consumer, order, _) = await Order100(api, shop, "pix");
        order.Status.ShouldBe("awaiting_payment");
        (await shop.Store.Owner.GetFromJsonAsync<List<SellerOrderDto>>("/api/v1/seller/orders"))!.ShouldBeEmpty(); // a loja só vê depois de pago

        await PayPix(api, consumer, order.Id);

        (await MyOrder(consumer, order.Id)).Status.ShouldBe("awaiting_acceptance");
        var payouts = (await shop.Store.Owner.GetFromJsonAsync<PayoutsDto>("/api/v1/seller/payouts"))!;
        var line = payouts.Lines.ShouldHaveSingleItem();
        line.CommissionCents.ShouldBe(1_000);
        line.NetCents.ShouldBe(9_000);
    }

    [Fact]
    public async Task CA_PAY_02_Webhook_repetido_confirma_uma_unica_vez()
    {
        var shop = await Shop(api);
        var (consumer, order, _) = await Order100(api, shop, "pix");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/me/orders/{order.Id}/payment") { Content = JsonContent.Create(new { }) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var payment = (await (await consumer.SendAsync(request)).Content.ReadFromJsonAsync<PaymentDto>())!;
        var webhook = api.Services.GetRequiredService<SimulatedGateway>().Settle(payment.Id, ProviderStatus.Paid)!.Value;

        for (var i = 0; i < 3; i++)
        {
            using var content = new StringContent(webhook.Body, System.Text.Encoding.UTF8, "application/json");
            content.Headers.Add(PaymentsModule.SignatureHeader, webhook.Signature);
            (await api.CreateClient().PostAsync("/api/v1/webhooks/payments/simulated", content)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        (await MyOrder(consumer, order.Id)).History.Count(h => h.Action == "paid").ShouldBe(1);
    }

    [Fact]
    public async Task CA_PAY_03_Estorno_parcial_reverte_o_split_na_proporcao()
    {
        var shop = await Shop(api);
        var (consumer, order, _) = await Order100(api, shop, "pix");
        await PayPix(api, consumer, order.Id);
        (await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/accept", new { })).StatusCode.ShouldBe(HttpStatusCode.OK);
        var line = (await MyOrder(consumer, order.Id)).Lines.Single(l => l.Name == "Calabresa");

        (await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/lines/{line.Id}/remove", new { reason = "Acabou a calabresa" })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var paymentId = (await consumer.GetFromJsonAsync<PaymentDto>($"/api/v1/me/orders/{order.Id}/payment"))!.Id.ToString("N");
        var (_, amount, split) = api.Services.GetRequiredService<SimulatedGateway>().RefundsMade.Last(r => r.ProviderId.Contains(paymentId));
        amount.ShouldBe(3_000);
        split.SellerCents.ShouldBe(2_700);
        split.CommissionCents.ShouldBe(300);
    }

    [Fact]
    public async Task CA_PAY_05_Webhook_com_assinatura_invalida_e_recusado()
    {
        using var content = new StringContent("""{"eventId":"evt_x","type":"payment.paid","providerPaymentId":"sim_pix_x"}""", System.Text.Encoding.UTF8, "application/json");
        content.Headers.Add(PaymentsModule.SignatureHeader, "assinatura-falsa");
        (await api.CreateClient().PostAsync("/api/v1/webhooks/payments/simulated", content)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task RN_PAY_05_Pix_vencido_cancela_o_pedido()
    {
        var shop = await Shop(api);
        var (consumer, order, _) = await Order100(api, shop, "pix");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/me/orders/{order.Id}/payment") { Content = JsonContent.Create(new { }) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var payment = (await (await consumer.SendAsync(request)).Content.ReadFromJsonAsync<PaymentDto>())!;

        // O PSP simulado da suíte responde "vencido" depois do prazo; a rotina consulta e cancela.
        await using var host = api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IClock>(new FixedClock(payment.ExpiresAt!.Value.AddMinutes(1)))));
        var gateway = host.Services.GetRequiredService<SimulatedGateway>();
        await gateway.CreatePixAsync(payment.Id, payment.AmountCents, new SplitPart(0, 0), payment.ExpiresAt!.Value, CancellationToken.None);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new ProcessPaymentExpirationsCommand())).Value.ShouldBeGreaterThanOrEqualTo(1);
        }

        (await MyOrder(consumer, order.Id)).Status.ShouldBe("cancelled");
        (await consumer.GetFromJsonAsync<PaymentDto>($"/api/v1/me/orders/{order.Id}/payment"))!.Status.ShouldBe("expired");
    }

    [Fact]
    public async Task RN_PAY_06_Cartao_recusado_nao_confirma_e_aprovado_confirma()
    {
        var shop = await Shop(api);
        var (consumer, order, _) = await Order100(api, shop, "card");

        async Task<HttpResponseMessage> Pay(string token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/me/orders/{order.Id}/payment") { Content = JsonContent.Create(new { cardToken = token }) };
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            return await consumer.SendAsync(request);
        }

        (await TestMarket.CodeOf(await Pay("tok_declined"))).ShouldBe("payments.card_declined");
        (await Pay("tok_approved")).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await MyOrder(consumer, order.Id)).Status.ShouldBe("awaiting_acceptance");
    }
}
