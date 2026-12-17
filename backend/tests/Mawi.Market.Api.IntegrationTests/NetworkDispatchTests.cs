using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Modules.Couriers.Application;
using Mawi.Market.Modules.Couriers.Infrastructure.Persistence;
using Mawi.Market.Modules.Delivery.Application;
using Mawi.Market.Modules.Delivery.Contracts;
using Mawi.Market.Modules.Delivery.Domain;
using Mawi.Market.Modules.Delivery.Infrastructure;
using Mawi.Market.Modules.Ordering.Application;
using Mawi.Market.Modules.Payments.Application;
using Shouldly;
using SkiaSharp;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>Critérios de aceite da SPEC-LOG-002 (F5-BE-02 — Despacho na Rede MAWI, ofertas sequenciais, privacidade e fallback).</summary>
[Collection(ApiCollection.Name)]
public sealed class NetworkDispatchTests(ApiFactory api)
{
    private static byte[] MakePng()
    {
        using var bmp = new SKBitmap(24, 24);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(new SKColor(40, 120, 200));
        }

        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }

    private async Task EnsureAllExistingCouriersOfflineAsync()
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CouriersDbContext>();
        await db.Profiles.Where(p => p.IsOnline).ExecuteUpdateAsync(s => s.SetProperty(p => p.IsOnline, false));
    }

    private async Task<(PizzaShop Shop, HttpClient Consumer, OrderDto Order)> CreateReadyOrderAsync(string paymentMethod = "cash_on_delivery")
    {
        var shop = await OrderingTests.Shop(api);
        var consumer = await TestMarket.Consumer(api);
        (await OrderingTests.Put(consumer, shop.Calabresa)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await OrderingTests.Put(consumer, shop.Marguerita)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var order = await OrderingTests.Place(consumer, await TestMarket.Address(consumer), paymentMethod);
        if (paymentMethod == "pix")
        {
            await OrderingTests.PayPix(api, consumer, order.Id);
        }

        (await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/accept", new { })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await shop.Store.Owner.PostAsync($"/api/v1/seller/orders/{order.Id}/ready", null)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var refreshed = (await consumer.GetFromJsonAsync<OrderDto>($"/api/v1/me/orders/{order.Id}"))!;
        return (shop, consumer, refreshed);
    }

    [Fact]
    public async Task CA_LOG_01_e_02_Oferta_transparente_recusa_sem_punicao_aceite_coleta_rastreio_e_historico_sem_endereco()
    {
        await EnsureAllExistingCouriersOfflineAsync();

        // Entregador A mais próximo da loja, Entregador B um pouco mais distante
        var (courierA, profileA, _) = await CouriersTests.RegisterAndApproveCourierAsync(
            api, fullName: "Entregador A Próximo", vehicleType: "motorcycle", goOnline: true,
            lat: TestMarket.StoreLat, lng: TestMarket.StoreLng);
        var (courierB, profileB, _) = await CouriersTests.RegisterAndApproveCourierAsync(
            api, fullName: "Entregador B Segundo", vehicleType: "motorcycle", goOnline: true,
            lat: TestMarket.StoreLat + 0.03, lng: TestMarket.StoreLng + 0.03);

        // Regra pública de ordenação acessível sem login
        var rules = await api.CreateClient().GetFromJsonAsync<DispatchRulesDto>("/api/v1/public/delivery/dispatch-rules");
        rules.ShouldNotBeNull();
        rules.WeightProximity.ShouldBe(0.50);
        rules.MaxCodeAttempts.ShouldBe(3);

        // Conecta SignalR no grupo courier:{accountId} do Entregador A para validar push em tempo real
        var tokenA = courierA.DefaultRequestHeaders.Authorization!.Parameter!;
        var offerReceivedSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress, "/hubs/market"), opts =>
            {
                opts.AccessTokenProvider = () => Task.FromResult<string?>(tokenA);
                opts.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
            })
            .Build();
        hub.On<object>(RealtimeEvents.CourierOfferReceived, _ => offerReceivedSignal.TrySetResult(true));
        await hub.StartAsync();

        var (shop, consumer, order) = await CreateReadyOrderAsync();

        // Loja solicita entregador na Rede MAWI
        var dispatchResp = await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/dispatch-network", new { });
        dispatchResp.StatusCode.ShouldBe(HttpStatusCode.OK, await dispatchResp.Content.ReadAsStringAsync());
        var job = (await dispatchResp.Content.ReadFromJsonAsync<DispatchJobDto>())!;
        job.Status.ShouldBe("searching");
        job.CourierPayoutCents.ShouldBeGreaterThan(0);

        // SignalR entrega evento courier.offer_received ao entregador A
        (await Task.WhenAny(offerReceivedSignal.Task, Task.Delay(3000))).ShouldBe(offerReceivedSignal.Task);

        // Entregador A vê a oferta com coleta, bairro, distância e ganho (RN-LOG-01)
        var offerA = (await courierA.GetFromJsonAsync<NetworkOfferDto>("/api/v1/courier/network/offers/current"))!;
        offerA.PickupStoreName.ShouldNotBeNullOrWhiteSpace();
        offerA.DestinationDistrict.ShouldNotBeNullOrWhiteSpace();
        offerA.EstimatedDistanceKm.ShouldBeGreaterThan(0);
        offerA.CourierPayoutCents.ShouldBe(job.CourierPayoutCents);

        // CA-LOG-05: Entregador B NÃO pode aceitar/recusar oferta de A (404)
        (await courierB.PostAsync($"/api/v1/courier/network/offers/{offerA.OfferId}/accept", null)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // CA-LOG-01: A recusa sem punição -> oferta vai imediatamente para B
        var declineResp = await courierA.PostAsync($"/api/v1/courier/network/offers/{offerA.OfferId}/decline", null);
        declineResp.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // A continua aprovado e online (zero punição)
        var profileAAfter = (await courierA.GetFromJsonAsync<CourierProfileDto>("/api/v1/courier/profile"))!;
        profileAAfter.Status.ShouldBe("approved");
        profileAAfter.IsOnline.ShouldBeTrue();

        // B recebe e aceita a oferta
        var offerB = (await courierB.GetFromJsonAsync<NetworkOfferDto>("/api/v1/courier/network/offers/current"))!;
        offerB.DispatchJobId.ShouldBe(job.Id);
        var acceptResp = await courierB.PostAsync($"/api/v1/courier/network/offers/{offerB.OfferId}/accept", null);
        acceptResp.StatusCode.ShouldBe(HttpStatusCode.OK, await acceptResp.Content.ReadAsStringAsync());
        var active = (await acceptResp.Content.ReadFromJsonAsync<ActiveNetworkDeliveryDto>())!;
        active.Status.ShouldBe("assigned");

        // RN-LOG-04: GPS antes da coleta é rejeitado (409)
        var earlyGps = await courierB.PostAsJsonAsync($"/api/v1/courier/network/deliveries/{active.DeliveryId}/position", new { latitude = TestMarket.IpesLat, longitude = TestMarket.IpesLng });
        earlyGps.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        // Coleta pelo número do pedido
        var pickupResp = await courierB.PostAsJsonAsync($"/api/v1/courier/network/deliveries/{active.DeliveryId}/pickup", new { pickupCode = order.Number.ToString() });
        pickupResp.StatusCode.ShouldBe(HttpStatusCode.OK, await pickupResp.Content.ReadAsStringAsync());
        (await pickupResp.Content.ReadFromJsonAsync<ActiveNetworkDeliveryDto>())!.Status.ShouldBe("on_the_way");

        // Rastreio GPS funciona durante a corrida e aparece para o consumidor
        (await courierB.PostAsJsonAsync($"/api/v1/courier/network/deliveries/{active.DeliveryId}/position", new { latitude = TestMarket.IpesLat, longitude = TestMarket.IpesLng }))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var tracking = (await consumer.GetFromJsonAsync<TrackingDto>($"/api/v1/me/orders/{order.Id}/tracking"))!;
        tracking.Latitude.ShouldNotBeNull();

        // Entrega com código de 4 dígitos do consumidor
        var completeResp = await courierB.PostAsJsonAsync($"/api/v1/courier/network/deliveries/{active.DeliveryId}/complete", new { code = order.DeliveryCode });
        completeResp.StatusCode.ShouldBe(HttpStatusCode.OK, await completeResp.Content.ReadAsStringAsync());
        (await completeResp.Content.ReadFromJsonAsync<ActiveNetworkDeliveryDto>())!.Status.ShouldBe("delivered");

        // CA-LOG-02: Histórico mostra bairro e ganho, NUNCA endereço completo nem telefone
        var historyRaw = await courierB.GetStringAsync("/api/v1/courier/network/deliveries/history");
        historyRaw.ShouldNotContain("destinationAddress");
        historyRaw.ShouldNotContain("customerPhone");
        var history = (await courierB.GetFromJsonAsync<List<NetworkDeliveryHistoryItemDto>>("/api/v1/courier/network/deliveries/history"))!;
        var item = history.ShouldHaveSingleItem();
        item.DeliveryId.ShouldBe(active.DeliveryId);
        item.DestinationDistrict.ShouldNotBeNullOrWhiteSpace();
        item.CourierPayoutCents.ShouldBe(job.CourierPayoutCents);
        item.ConfirmedWithCode.ShouldBeTrue();
    }

    [Fact]
    public async Task CA_LOG_03_Tres_erros_de_codigo_bloqueiam_e_exigem_foto_e_suporte()
    {
        await EnsureAllExistingCouriersOfflineAsync();
        var (courier, _, _) = await CouriersTests.RegisterAndApproveCourierAsync(api, fullName: "Entregador C Código", goOnline: true);
        var (shop, _, order) = await CreateReadyOrderAsync();

        (await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/dispatch-network", new { })).StatusCode.ShouldBe(HttpStatusCode.OK);
        var offer = (await courier.GetFromJsonAsync<NetworkOfferDto>("/api/v1/courier/network/offers/current"))!;
        var active = (await (await courier.PostAsync($"/api/v1/courier/network/offers/{offer.OfferId}/accept", null)).Content.ReadFromJsonAsync<ActiveNetworkDeliveryDto>())!;
        (await courier.PostAsJsonAsync($"/api/v1/courier/network/deliveries/{active.DeliveryId}/pickup", new { pickupCode = order.Number.ToString() })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var wrong = order.DeliveryCode == "0000" ? "1111" : "0000";
        (await TestMarket.CodeOf(await courier.PostAsJsonAsync($"/api/v1/courier/network/deliveries/{active.DeliveryId}/complete", new { code = wrong }))).ShouldBe("delivery.code_wrong");
        (await TestMarket.CodeOf(await courier.PostAsJsonAsync($"/api/v1/courier/network/deliveries/{active.DeliveryId}/complete", new { code = wrong }))).ShouldBe("delivery.code_wrong");

        // 3ª falha => delivery.code_attempts_exceeded (409)
        var third = await courier.PostAsJsonAsync($"/api/v1/courier/network/deliveries/{active.DeliveryId}/complete", new { code = wrong });
        third.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(third)).ShouldBe("delivery.code_attempts_exceeded");

        // Sem foto falha
        var noPhoto = await courier.PostAsJsonAsync($"/api/v1/courier/network/deliveries/{active.DeliveryId}/complete-with-support", new { supportNote = "Protocolo #7788" });
        noPhoto.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Envia foto de prova e conclui com registro de suporte
        using var form = new MultipartFormDataContent();
        var img = new ByteArrayContent(MakePng());
        img.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(img, "file", "prova.png");
        (await courier.PostAsync($"/api/v1/courier/network/deliveries/{active.DeliveryId}/proof", form)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var done = await courier.PostAsJsonAsync($"/api/v1/courier/network/deliveries/{active.DeliveryId}/complete-with-support", new { supportNote = "Contato suporte #7788 validado" });
        done.StatusCode.ShouldBe(HttpStatusCode.OK, await done.Content.ReadAsStringAsync());
        (await done.Content.ReadFromJsonAsync<ActiveNetworkDeliveryDto>())!.Status.ShouldBe("delivered");
    }

    [Fact]
    public async Task CA_LOG_04_Sem_entregador_aciona_fallback_ou_cancelamento_sem_penalidade_com_estorno()
    {
        await EnsureAllExistingCouriersOfflineAsync();
        var (shop, consumer, order) = await CreateReadyOrderAsync(paymentMethod: "pix");

        // Sem entregadores online => vai imediatamente para no_courier_found
        var dispatchResp = await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/dispatch-network", new { });
        dispatchResp.StatusCode.ShouldBe(HttpStatusCode.OK, await dispatchResp.Content.ReadAsStringAsync());
        var job = (await dispatchResp.Content.ReadFromJsonAsync<DispatchJobDto>())!;
        job.Status.ShouldBe("no_courier_found");

        // Loja escolhe cancelar sem penalidade com estorno integral ao cliente (RN-LOG-05)
        var cancelResp = await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/cancel-no-courier", new { reason = "Sem entregador disponível" });
        cancelResp.StatusCode.ShouldBe(HttpStatusCode.OK, await cancelResp.Content.ReadAsStringAsync());
        (await cancelResp.Content.ReadFromJsonAsync<DispatchJobDto>())!.Status.ShouldBe("cancelled");

        var afterOrder = (await consumer.GetFromJsonAsync<OrderDto>($"/api/v1/me/orders/{order.Id}"))!;
        afterOrder.Status.ShouldBe("cancelled");
    }

    [Fact]
    public async Task CA_LOG_05_Pedido_gas_GLP_bloqueado_na_Rede_MAWI_RN_GAS_02()
    {
        await EnsureAllExistingCouriersOfflineAsync();
        var shop = await OrderingTests.Shop(api);
        var sectionId = await TestMarket.Section(shop.Store.Owner, "Gás");
        var catId = await TestMarket.CategoryId(api, "Lanches");
        var glpItemId = await TestMarket.Item(shop.Store.Owner, sectionId, catId, "Gás P13 (troca)", 11500);

        var consumer = await TestMarket.Consumer(api);
        (await OrderingTests.Put(consumer, glpItemId)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var order = await OrderingTests.Place(consumer, await TestMarket.Address(consumer), "cash_on_delivery");
        (await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/accept", new { })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await shop.Store.Owner.PostAsync($"/api/v1/seller/orders/{order.Id}/ready", null)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var blocked = await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/dispatch-network", new { });
        blocked.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await TestMarket.CodeOf(blocked)).ShouldBe("delivery.glp_own_courier_only");
    }
}
