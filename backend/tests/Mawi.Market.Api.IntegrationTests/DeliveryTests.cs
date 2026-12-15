using System.Net;
using System.Net.Http.Json;
using Mawi.Market.Modules.Delivery.Application;
using Mawi.Market.Modules.Ordering.Application;
using Mawi.Market.Modules.Payments.Application;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>SPEC-DLV-001: entrega pelo entregador da própria loja.</summary>
[Collection(ApiCollection.Name)]
public sealed class DeliveryTests(ApiFactory api)
{
    private sealed record Ready(PizzaShop Shop, HttpClient Consumer, Guid OrderId, HttpClient Courier, Guid CourierId, Guid DeliveryId);

    private static async Task Advance(HttpClient owner, Guid orderId)
    {
        (await owner.PostAsJsonAsync($"/api/v1/seller/orders/{orderId}/accept", new { })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await owner.PostAsync($"/api/v1/seller/orders/{orderId}/ready", null)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private static async Task<SellerDeliveryDto> Assign(HttpClient owner, Guid orderId, Guid courierId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/seller/orders/{orderId}/courier") { Content = JsonContent.Create(new { courierAccountId = courierId }) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var response = await owner.SendAsync(request);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<SellerDeliveryDto>())!;
    }

    private static async Task<HttpResponseMessage> Act(HttpClient courier, Guid deliveryId, string action, object? body = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/courier/deliveries/{deliveryId}/{action}") { Content = JsonContent.Create(body ?? new { }) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await courier.SendAsync(request);
    }

    /// <summary>Pedido pronto da loja, já atribuído ao entregador e saído para entrega.</summary>
    private async Task<Ready> OnTheWay(Func<PizzaShop, HttpClient, Task>? fillCart = null, PizzaShop? existing = null, string method = "cash_on_delivery")
    {
        var shop = existing ?? await OrderingTests.Shop(api);
        var consumer = await TestMarket.Consumer(api);
        if (fillCart is null)
        {
            (await OrderingTests.Put(consumer, shop.Calabresa)).StatusCode.ShouldBe(HttpStatusCode.OK);
            (await OrderingTests.Put(consumer, shop.Marguerita)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        else
        {
            await fillCart(shop, consumer);
        }

        var order = await OrderingTests.Place(consumer, await TestMarket.Address(consumer), method);
        if (method == "pix")
        {
            await OrderingTests.PayPix(api, consumer, order.Id);
        }

        await Advance(shop.Store.Owner, order.Id);
        var (courier, courierId) = await TestMarket.Member(api, shop.Store, "courier", "courier");
        var delivery = await Assign(shop.Store.Owner, order.Id, courierId);
        (await Act(courier, delivery.Id, "start")).StatusCode.ShouldBe(HttpStatusCode.OK);
        return new Ready(shop, consumer, order.Id, courier, courierId, delivery.Id);
    }

    private static async Task<OrderDto> MyOrder(HttpClient consumer, Guid id) => (await consumer.GetFromJsonAsync<OrderDto>($"/api/v1/me/orders/{id}"))!;

    [Fact]
    public async Task CA_DLV1_01_Codigo_certo_conclui_a_entrega()
    {
        var ready = await OnTheWay();
        var mine = (await ready.Courier.GetFromJsonAsync<List<CourierDeliveryDto>>("/api/v1/courier/deliveries"))!.ShouldHaveSingleItem();
        mine.RequiresCode.ShouldBeTrue();
        mine.Status.ShouldBe("on_the_way");
        (await MyOrder(ready.Consumer, ready.OrderId)).Status.ShouldBe("out_for_delivery");

        var code = (await MyOrder(ready.Consumer, ready.OrderId)).DeliveryCode!;
        (await TestMarket.CodeOf(await Act(ready.Courier, ready.DeliveryId, "confirm", new { }))).ShouldBe("delivery.code_required");
        var done = await Act(ready.Courier, ready.DeliveryId, "confirm", new { code });
        done.StatusCode.ShouldBe(HttpStatusCode.OK);

        (await MyOrder(ready.Consumer, ready.OrderId)).Status.ShouldBe("delivered");
        (await ready.Courier.GetFromJsonAsync<List<CourierDeliveryDto>>("/api/v1/courier/deliveries"))!.ShouldBeEmpty();
        // Pago na entrega: a comissão vira débito da loja (SPEC-PAY-001).
        (await ready.Shop.Store.Owner.GetFromJsonAsync<PayoutsDto>("/api/v1/seller/payouts"))!.PendingDebitCents.ShouldBe(1_000);
    }

    [Fact]
    public async Task CA_DLV1_02_e_RN_DLV1_04_Cinco_codigos_errados_bloqueiam_e_exigem_foto_e_justificativa()
    {
        var ready = await OnTheWay();
        var code = (await MyOrder(ready.Consumer, ready.OrderId)).DeliveryCode!;
        var wrong = code == "0000" ? "1111" : "0000";
        for (var i = 0; i < 4; i++)
        {
            (await TestMarket.CodeOf(await Act(ready.Courier, ready.DeliveryId, "confirm", new { code = wrong }))).ShouldBe("delivery.code_wrong");
        }

        (await TestMarket.CodeOf(await Act(ready.Courier, ready.DeliveryId, "confirm", new { code = wrong }))).ShouldBe("delivery.code_locked");
        (await TestMarket.CodeOf(await Act(ready.Courier, ready.DeliveryId, "confirm", new { code }))).ShouldBe("delivery.code_locked");
        (await TestMarket.CodeOf(await Act(ready.Courier, ready.DeliveryId, "confirm", new { }))).ShouldBe("delivery.justification_required");

        // RN-DLV1-04: sem o código, só com foto + justificativa.
        const string why = "Cliente não lembrava o código; entregue ao porteiro";
        (await TestMarket.CodeOf(await Act(ready.Courier, ready.DeliveryId, "confirm", new { justification = why }))).ShouldBe("delivery.photo_required");
        (await ready.Courier.PostAsync($"/api/v1/courier/deliveries/{ready.DeliveryId}/proof", FilesTests.Upload(FilesTests.TinyPng(), "prova.png"))).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Act(ready.Courier, ready.DeliveryId, "confirm", new { justification = why })).StatusCode.ShouldBe(HttpStatusCode.OK);
        var delivery = (await ready.Shop.Store.Owner.GetFromJsonAsync<SellerDeliveryDto>($"/api/v1/seller/orders/{ready.OrderId}/delivery"))!;
        delivery.ConfirmedWithCode.ShouldBeFalse();
        delivery.Justification.ShouldNotBeNull();
        delivery.HasProofPhoto.ShouldBeTrue();
        var proof = await ready.Shop.Store.Owner.GetAsync($"/api/v1/seller/orders/{ready.OrderId}/delivery/proof");
        proof.StatusCode.ShouldBe(HttpStatusCode.OK);
        proof.Content.Headers.ContentType!.MediaType.ShouldBe("image/png");
    }

    [Fact]
    public async Task CA_DLV1_03_Troca_de_botijao_exige_marcar_o_vasilhame()
    {
        var shop = await OrderingTests.Shop(api);
        var added = await shop.Store.Owner.PostAsJsonAsync("/api/v1/seller/licenses", new { type = Mawi.Market.Modules.Sellers.Contracts.LicenseTypes.AnpGlpReseller, number = "ANP-0001", validUntil = DateOnly.FromDateTime(DateTime.UtcNow.AddYears(1)) });
        var license = (await added.Content.ReadFromJsonAsync<Mawi.Market.Modules.Sellers.Application.LicenseDto>())!;
        var reviewer = TestMarket.WithPermissions(api, Mawi.Market.Modules.Sellers.Contracts.SellersPermissions.Review);
        (await reviewer.PostAsync($"/api/v1/admin/sellers/{shop.Store.SellerId}/licenses/{license.Id}/approve", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var gas = await TestMarket.Item(shop.Store.Owner, await TestMarket.Section(shop.Store.Owner, "Gás"), await TestMarket.CategoryId(api, "Gás de cozinha"), "Gás P13 (troca)", 11500, new { botijao = "P13", troca = "true" });
        var ready = await OnTheWay(async (_, consumer) => (await OrderingTests.Put(consumer, gas)).StatusCode.ShouldBe(HttpStatusCode.OK), shop);
        var code = (await MyOrder(ready.Consumer, ready.OrderId)).DeliveryCode!;

        (await TestMarket.CodeOf(await Act(ready.Courier, ready.DeliveryId, "confirm", new { code }))).ShouldBe("delivery.cylinder_exchange_required");
        (await Act(ready.Courier, ready.DeliveryId, "cylinder", new { cylinder = "received" })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Act(ready.Courier, ready.DeliveryId, "confirm", new { code })).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CA_DLV1_04_Sem_documento_o_item_18_volta_e_e_estornado()
    {
        var shop = await OrderingTests.Shop(api);
        var op = TestMarket.WithPermissions(api, Mawi.Market.Modules.Taxonomy.Contracts.TaxonomyPermissions.Manage);
        var created = await op.PostAsJsonAsync("/api/v1/admin/categories", new
        {
            vertical = "delivery", parentId = await TestMarket.CategoryId(api, "Doces"), name = $"Licor {Guid.NewGuid():N}"[..20], slug = (string?)null, icon = (string?)null,
            rules = new { requiredLicenses = Array.Empty<string>(), minimumAge = 18, prohibited = false, saleFrom = (string?)null, saleTo = (string?)null },
        });
        var category = (await created.Content.ReadFromJsonAsync<Mawi.Market.Modules.Taxonomy.Application.AdminCategoryRefDto>())!.Id;
        var liquor = await TestMarket.Item(shop.Store.Owner, await TestMarket.Section(shop.Store.Owner, "Doces"), category, "Bombom de licor", 1500);

        var ready = await OnTheWay(async (s, consumer) =>
        {
            (await consumer.PatchAsJsonAsync("/api/v1/me", new { birthDate = "1990-01-01" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await OrderingTests.Put(consumer, s.Calabresa)).StatusCode.ShouldBe(HttpStatusCode.OK);
            (await OrderingTests.Put(consumer, liquor)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }, shop, "pix");
        var code = (await MyOrder(ready.Consumer, ready.OrderId)).DeliveryCode!;

        (await TestMarket.CodeOf(await Act(ready.Courier, ready.DeliveryId, "confirm", new { code }))).ShouldBe("delivery.age_check_required");
        (await Act(ready.Courier, ready.DeliveryId, "age-check", new { documentOk = false })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Act(ready.Courier, ready.DeliveryId, "confirm", new { code })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var order = await MyOrder(ready.Consumer, ready.OrderId);
        order.Status.ShouldBe("delivered");
        order.Lines.Single(l => l.Name == "Bombom de licor").Removed.ShouldBeTrue();
        order.TotalCents.ShouldBe(3000 + 600); // a taxa de entrega não volta
        (await ready.Consumer.GetFromJsonAsync<PaymentDto>($"/api/v1/me/orders/{ready.OrderId}/payment"))!.RefundedCents.ShouldBe(1500);
    }

    [Fact]
    public async Task CA_DLV1_05_Entregador_de_outra_loja_recebe_403()
    {
        var ready = await OnTheWay();
        var other = await TestMarket.ApprovedStore(api);
        var (stranger, _) = await TestMarket.Member(api, other, "courier", "courier");

        (await Act(stranger, ready.DeliveryId, "confirm", new { code = "1234" })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await Act(stranger, ready.DeliveryId, "position", new { latitude = -22.31, longitude = -49.06 })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await stranger.GetFromJsonAsync<List<CourierDeliveryDto>>("/api/v1/courier/deliveries"))!.ShouldBeEmpty();

        // Outro entregador da mesma loja, não atribuído, também não.
        var (colleague, _) = await TestMarket.Member(api, ready.Shop.Store, "courier", "courier");
        (await Act(colleague, ready.DeliveryId, "confirm", new { code = "1234" })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CA_DLV1_06_Entrega_concluida_nao_envia_mais_a_posicao()
    {
        var ready = await OnTheWay();
        (await Act(ready.Courier, ready.DeliveryId, "position", new { latitude = -22.3100, longitude = -49.0650 })).StatusCode.ShouldBe(HttpStatusCode.OK);
        var tracking = (await ready.Consumer.GetFromJsonAsync<TrackingDto>($"/api/v1/me/orders/{ready.OrderId}/tracking"))!;
        tracking.Latitude.ShouldBe(-22.3100);
        tracking.Status.ShouldBe("out_for_delivery");

        var code = (await MyOrder(ready.Consumer, ready.OrderId)).DeliveryCode!;
        (await Act(ready.Courier, ready.DeliveryId, "confirm", new { code })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var after = (await ready.Consumer.GetFromJsonAsync<TrackingDto>($"/api/v1/me/orders/{ready.OrderId}/tracking"))!;
        after.Status.ShouldBe("delivered");
        after.Latitude.ShouldBeNull();
        after.Longitude.ShouldBeNull();
        (await TestMarket.CodeOf(await Act(ready.Courier, ready.DeliveryId, "position", new { latitude = -22.31, longitude = -49.06 }))).ShouldBe("delivery.invalid_transition");
    }

    [Fact]
    public async Task RN_DLV1_02_Troca_de_entregador_so_antes_da_saida()
    {
        var shop = await OrderingTests.Shop(api);
        var (consumer, order, _) = await OrderingTests.Order100(api, shop, "cash_on_delivery");
        var (_, first) = await TestMarket.Member(api, shop.Store, "courier", "courier");
        var (secondClient, second) = await TestMarket.Member(api, shop.Store, "courier", "courier");
        var (kitchen, kitchenId) = await TestMarket.Member(api, shop.Store, "kitchen");

        (await TestMarket.CodeOf(await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/courier", new { courierAccountId = first }))).ShouldBe("delivery.order_not_ready");
        await Advance(shop.Store.Owner, order.Id);
        (await TestMarket.CodeOf(await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/courier", new { courierAccountId = kitchenId }))).ShouldBe("delivery.not_a_courier");
        (await kitchen.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/courier", new { courierAccountId = first })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        await Assign(shop.Store.Owner, order.Id, first);
        var delivery = await Assign(shop.Store.Owner, order.Id, second);
        delivery.CourierAccountId.ShouldBe(second);
        (await shop.Store.Owner.GetFromJsonAsync<List<CourierDto>>("/api/v1/seller/couriers"))!.Count.ShouldBe(2);

        (await Act(secondClient, delivery.Id, "start")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await TestMarket.CodeOf(await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/courier", new { courierAccountId = first }))).ShouldBe("delivery.already_started");
        (await MyOrder(consumer, order.Id)).Status.ShouldBe("out_for_delivery");
    }
}
