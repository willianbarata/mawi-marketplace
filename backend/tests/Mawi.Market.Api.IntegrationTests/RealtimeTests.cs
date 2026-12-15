using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Modules.Delivery.Application;
using Mawi.Market.Modules.Delivery.Infrastructure;
using Mawi.Market.Modules.Identity.Infrastructure.Persistence;
using Mawi.Market.Modules.Notifications.Application;
using Mawi.Market.Modules.Notifications.Contracts;
using Mawi.Market.Modules.Notifications.Infrastructure;
using Mawi.Market.Modules.Ordering.Infrastructure.Persistence;
using Mawi.Market.Web.Realtime;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>SPEC-RT-001: tempo real via SignalR (grupos autorizados, sem dados pessoais) e push de eventos transacionais.</summary>
[Collection(ApiCollection.Name)]
public sealed class RealtimeTests(ApiFactory api)
{
    private async Task<HubConnection> ConnectAsync(string accessToken)
    {
        var hubUri = new Uri(api.Server.BaseAddress, $"{MarketHub.Path}?access_token={Uri.EscapeDataString(accessToken)}");
        var connection = new HubConnectionBuilder()
            .WithUrl(hubUri, options =>
            {
                options.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
                options.Transports = HttpTransportType.WebSockets;
                options.SkipNegotiation = true;
                options.WebSocketFactory = async (context, cancellationToken) =>
                {
                    var ws = api.Server.CreateWebSocketClient();
                    return await ws.ConnectAsync(context.Uri, cancellationToken);
                };
            })
            .Build();
        await connection.StartAsync();
        return connection;
    }

    private async Task FlushOutboxesAsync()
    {
        var scopes = api.Services.GetRequiredService<IServiceScopeFactory>();
        while (await OutboxProcessor<OrderingDbContext>.ProcessBatchAsync(scopes, NullLogger.Instance, CancellationToken.None) > 0)
        {
        }

        while (await OutboxProcessor<DeliveryDbContext>.ProcessBatchAsync(scopes, NullLogger.Instance, CancellationToken.None) > 0)
        {
        }

        while (await OutboxProcessor<IdentityDbContext>.ProcessBatchAsync(scopes, NullLogger.Instance, CancellationToken.None) > 0)
        {
        }
    }

    private static async Task<string> TokenForMemberAsync(ApiFactory api, TestStore store, string role, string app = "partner")
    {
        var phone = TestMarket.NewPhone();
        (await store.Owner.PostAsJsonAsync("/api/v1/seller/invitations", new { phone, role })).StatusCode.ShouldBe(HttpStatusCode.Created);
        var tokens = await TestMarket.Login(api, phone, app);
        var me = TestMarket.As(api, tokens.AccessToken);
        var invitation = (await me.GetFromJsonAsync<List<Mawi.Market.Modules.Sellers.Application.MyInvitationDto>>("/api/v1/me/invitations"))!
            .Single(i => i.SellerId == store.SellerId);
        (await me.PostAsync($"/api/v1/me/invitations/{invitation.Id}/accept", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var renewed = await TestMarket.Renew(api, tokens.RefreshToken, app);
        return renewed.AccessToken;
    }

    [Fact]
    public async Task CA_RT_01_Pedido_novo_chega_ao_hub_da_loja()
    {
        var shop = await OrderingTests.Shop(api);
        var attendantToken = await TokenForMemberAsync(api, shop.Store, "attendant");

        await using var hub = await ConnectAsync(attendantToken);
        await hub.InvokeAsync("JoinSeller", shop.Store.SellerId);

        var received = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<JsonElement>(RealtimeEvents.OrderPlaced, payload => received.TrySetResult(payload));

        var sw = Stopwatch.StartNew();
        var (_, order, _) = await OrderingTests.Order100(api, shop, "cash_on_delivery");
        await FlushOutboxesAsync();

        var evt = await received.Task.WaitAsync(TimeSpan.FromSeconds(2));
        sw.Stop();
        sw.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(2));
        evt.GetProperty("orderId").GetGuid().ShouldBe(order.Id);
        evt.GetProperty("number").GetInt32().ShouldBe(order.Number);
        evt.GetProperty("status").GetString().ShouldBe("awaiting_acceptance");
    }

    [Fact]
    public async Task CA_RT_02_Nao_membro_nao_entra_no_grupo_da_loja()
    {
        var shopA = await OrderingTests.Shop(api);
        var shopB = await OrderingTests.Shop(api);

        var attendantAToken = await TokenForMemberAsync(api, shopA.Store, "attendant");
        var courierBToken = await TokenForMemberAsync(api, shopB.Store, "courier", "courier");

        await using var hubA = await ConnectAsync(attendantAToken);
        var receivedByA = false;
        hubA.On<JsonElement>(RealtimeEvents.OrderPlaced, _ => receivedByA = true);

        // Membro da loja A não pode entrar no grupo da loja B.
        var ex = await Should.ThrowAsync<HubException>(() => hubA.InvokeAsync("JoinSeller", shopB.Store.SellerId));
        ex.Message.ShouldContain("realtime.forbidden");

        // Entregador da loja B também não entra no grupo de frente da loja B (RN-RT-01).
        await using var hubCourier = await ConnectAsync(courierBToken);
        var courierEx = await Should.ThrowAsync<HubException>(() => hubCourier.InvokeAsync("JoinSeller", shopB.Store.SellerId));
        courierEx.Message.ShouldContain("realtime.forbidden");

        // Pedido na loja B não chega para o atendente da loja A.
        await OrderingTests.Order100(api, shopB, "cash_on_delivery");
        await FlushOutboxesAsync();
        await Task.Delay(150);
        receivedByA.ShouldBeFalse();
    }

    [Fact]
    public async Task CA_RT_03_Evento_de_status_sem_dado_pessoal()
    {
        var shop = await OrderingTests.Shop(api);
        var consumerPhone = TestMarket.NewPhone();
        var consumerTokens = await TestMarket.Login(api, consumerPhone, "consumer");
        var consumer = TestMarket.As(api, consumerTokens.AccessToken);
        (await consumer.PatchAsJsonAsync("/api/v1/me", new { name = "Maria Sigilosa", email = "maria@teste.com" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await OrderingTests.Put(consumer, shop.Calabresa)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await OrderingTests.Put(consumer, shop.Marguerita)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var order = await OrderingTests.Place(consumer, await TestMarket.Address(consumer), "cash_on_delivery");
        await FlushOutboxesAsync();

        // Outro consumidor não pode entrar no grupo deste pedido.
        var intruderTokens = await TestMarket.Login(api, TestMarket.NewPhone(), "consumer");
        await using var intruderHub = await ConnectAsync(intruderTokens.AccessToken);
        await Should.ThrowAsync<HubException>(() => intruderHub.InvokeAsync("JoinOrder", order.Id));

        await using var hub = await ConnectAsync(consumerTokens.AccessToken);
        await hub.InvokeAsync("JoinOrder", order.Id);
        var received = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<JsonElement>(RealtimeEvents.OrderStatusChanged, payload => received.TrySetResult(payload));

        (await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/accept", new { })).StatusCode.ShouldBe(HttpStatusCode.OK);
        await FlushOutboxesAsync();

        var evt = await received.Task.WaitAsync(TimeSpan.FromSeconds(2));
        evt.GetProperty("orderId").GetGuid().ShouldBe(order.Id);
        evt.GetProperty("status").GetString().ShouldBe("accepted");
        var raw = evt.GetRawText();
        raw.ShouldNotContain("Maria");
        raw.ShouldNotContain(consumerPhone);
        raw.ShouldNotContain("Ipês");
        raw.ShouldNotContain("phone", Case.Insensitive);
        raw.ShouldNotContain("address", Case.Insensitive);
    }

    [Fact]
    public async Task CA_RT_04_Pedido_novo_envia_push_alta_prioridade_com_som_pedido_novo()
    {
        var shop = await OrderingTests.Shop(api);
        var (attendant, _) = await TestMarket.Member(api, shop.Store, "attendant");
        const string pushToken = "ExponentPushToken[ca-rt-04-attendant]";
        (await attendant.PutAsJsonAsync("/api/v1/me/devices/dev-ca-rt-04/push-token", new { platform = "android", token = pushToken }))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var outbox = api.Services.GetRequiredService<SimulatedPushOutbox>();
        var (_, order, _) = await OrderingTests.Order100(api, shop, "cash_on_delivery");
        await FlushOutboxesAsync();

        var sent = outbox.Sent.LastOrDefault(m => m.Tokens.Contains(pushToken));
        sent.ShouldNotBeNull();
        sent.Priority.ShouldBe("high");
        sent.Sound.ShouldBe("pedido_novo");
        sent.Data!["orderId"].ShouldBe(order.Id.ToString());
    }

    [Fact]
    public async Task CA_RT_05_Logout_apaga_token_e_nao_recebe_mais_push()
    {
        var shop = await OrderingTests.Shop(api);
        var phone = TestMarket.NewPhone();
        (await shop.Store.Owner.PostAsJsonAsync("/api/v1/seller/invitations", new { phone, role = "attendant" })).StatusCode.ShouldBe(HttpStatusCode.Created);

        var anonymous = api.CreateClient();
        await anonymous.PostAsJsonAsync("/api/v1/auth/otp", new { phone });
        var code = api.Services.GetRequiredService<Mawi.Market.Modules.Identity.Infrastructure.SimulatedOtpOutbox>().LastCodeFor(phone)!;
        const string deviceId = "device-ca-rt-05";
        var loginResp = await anonymous.PostAsJsonAsync("/api/v1/auth/otp/verify", new { phone, code, app = "partner", deviceId, deviceName = "Pixel", platform = "android" });
        loginResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var tokens = (await loginResp.Content.ReadFromJsonAsync<Mawi.Market.Modules.Identity.Application.AuthTokens>())!;
        var attendant = TestMarket.As(api, tokens.AccessToken);
        var inv = (await attendant.GetFromJsonAsync<List<Mawi.Market.Modules.Sellers.Application.MyInvitationDto>>("/api/v1/me/invitations"))!
            .Single(i => i.SellerId == shop.Store.SellerId);
        (await attendant.PostAsync($"/api/v1/me/invitations/{inv.Id}/accept", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        const string pushToken = "ExponentPushToken[ca-rt-05-logout]";
        (await attendant.PutAsJsonAsync($"/api/v1/me/devices/{deviceId}/push-token", new { platform = "android", token = pushToken }))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // Logout encerra a sessão e dispara SessionRevokedIntegrationEvent → remove o token.
        (await attendant.PostAsync("/api/v1/me/logout", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await FlushOutboxesAsync();

        var outbox = api.Services.GetRequiredService<SimulatedPushOutbox>();
        var before = outbox.Sent.Count(m => m.Tokens.Contains(pushToken));
        await OrderingTests.Order100(api, shop, "cash_on_delivery");
        await FlushOutboxesAsync();

        outbox.Sent.Count(m => m.Tokens.Contains(pushToken)).ShouldBe(before);
    }

    [Fact]
    public async Task CA_RT_06_Posicao_so_com_entrega_em_andamento()
    {
        var shop = await OrderingTests.Shop(api);
        var consumerTokens = await TestMarket.Login(api, TestMarket.NewPhone(), "consumer");
        var consumer = TestMarket.As(api, consumerTokens.AccessToken);
        (await OrderingTests.Put(consumer, shop.Calabresa)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await OrderingTests.Put(consumer, shop.Marguerita)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var order = await OrderingTests.Place(consumer, await TestMarket.Address(consumer), "cash_on_delivery");

        (await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/accept", new { })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await shop.Store.Owner.PostAsync($"/api/v1/seller/orders/{order.Id}/ready", null)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var (courier, courierId) = await TestMarket.Member(api, shop.Store, "courier", "courier");
        var assignReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/seller/orders/{order.Id}/courier") { Content = JsonContent.Create(new { courierAccountId = courierId }) };
        assignReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var delivery = (await (await shop.Store.Owner.SendAsync(assignReq)).Content.ReadFromJsonAsync<SellerDeliveryDto>())!;

        await using var hub = await ConnectAsync(consumerTokens.AccessToken);
        await hub.InvokeAsync("JoinOrder", order.Id);
        var positions = new List<JsonElement>();
        var firstPos = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<JsonElement>(RealtimeEvents.DeliveryPosition, payload =>
        {
            positions.Add(payload);
            firstPos.TrySetResult(payload);
        });

        // Antes de sair: posição é recusada e nada vai ao hub.
        (await courier.PostAsJsonAsync($"/api/v1/courier/deliveries/{delivery.Id}/position", new { latitude = -22.31, longitude = -49.06 }))
            .StatusCode.ShouldBe(HttpStatusCode.Conflict);
        await Task.Delay(100);
        positions.ShouldBeEmpty();

        // Sai para entrega → envia posição → consumidor recebe delivery.position.
        var startReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/courier/deliveries/{delivery.Id}/start") { Content = JsonContent.Create(new { }) };
        startReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await courier.SendAsync(startReq)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await courier.PostAsJsonAsync($"/api/v1/courier/deliveries/{delivery.Id}/position", new { latitude = -22.311, longitude = -49.065 }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        var evt = await firstPos.Task.WaitAsync(TimeSpan.FromSeconds(2));
        evt.GetProperty("latitude").GetDouble().ShouldBe(-22.311, 0.0001);
        evt.GetProperty("longitude").GetDouble().ShouldBe(-49.065, 0.0001);

        // RN-RT-06: segunda posição em menos de 5 s não é retransmitida.
        (await courier.PostAsJsonAsync($"/api/v1/courier/deliveries/{delivery.Id}/position", new { latitude = -22.312, longitude = -49.066 }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        await Task.Delay(150);
        positions.Count.ShouldBe(1);

        // Conclui entrega → nenhuma posição é transmitida depois.
        var code = (await consumer.GetFromJsonAsync<Mawi.Market.Modules.Ordering.Application.OrderDto>($"/api/v1/me/orders/{order.Id}"))!.DeliveryCode!;
        var confirmReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/courier/deliveries/{delivery.Id}/confirm") { Content = JsonContent.Create(new { code }) };
        confirmReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await courier.SendAsync(confirmReq)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await courier.PostAsJsonAsync($"/api/v1/courier/deliveries/{delivery.Id}/position", new { latitude = -22.313, longitude = -49.067 }))
            .StatusCode.ShouldBe(HttpStatusCode.Conflict);
        await Task.Delay(150);
        positions.Count.ShouldBe(1);
    }

    [Fact]
    public async Task RN_RT_04_e_RN_RT_07_Preferencias_entregador_e_token_nao_registrado()
    {
        var shop = await OrderingTests.Shop(api);
        var consumerTokens = await TestMarket.Login(api, TestMarket.NewPhone(), "consumer");
        var consumer = TestMarket.As(api, consumerTokens.AccessToken);

        // Não permite desligar "pedido novo".
        var bad = await consumer.PutAsJsonAsync("/api/v1/me/notification-preferences", new
        {
            preferences = new[] { new { type = NotificationTypes.OrderPlaced, enabled = false } },
        });
        bad.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await TestMarket.CodeOf(bad)).ShouldBe("notifications.order_placed_required");

        // Consumidor desliga "order_accepted" → não recebe push quando loja aceita.
        const string consumerPush = "ExponentPushToken[rn-rt-04-consumer]";
        (await consumer.PutAsJsonAsync("/api/v1/me/devices/dev-pref/push-token", new { platform = "ios", token = consumerPush })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var updated = await consumer.PutAsJsonAsync("/api/v1/me/notification-preferences", new
        {
            preferences = new[] { new { type = NotificationTypes.OrderAccepted, enabled = false } },
        });
        updated.StatusCode.ShouldBe(HttpStatusCode.OK);
        var prefs = (await updated.Content.ReadFromJsonAsync<List<NotificationPreferenceDto>>())!;
        prefs.Single(p => p.Type == NotificationTypes.OrderAccepted).Enabled.ShouldBeFalse();
        prefs.Single(p => p.Type == NotificationTypes.OrderPlaced).CanDisable.ShouldBeFalse();

        // Entregador conectado recebe CourierAssigned no grupo courier:{accountId} (auto-join pelo token).
        var courierPhone = TestMarket.NewPhone();
        (await shop.Store.Owner.PostAsJsonAsync("/api/v1/seller/invitations", new { phone = courierPhone, role = "courier" })).StatusCode.ShouldBe(HttpStatusCode.Created);
        var courierTokens = await TestMarket.Login(api, courierPhone, "courier");
        var courierMe = TestMarket.As(api, courierTokens.AccessToken);
        var courierInv = (await courierMe.GetFromJsonAsync<List<Mawi.Market.Modules.Sellers.Application.MyInvitationDto>>("/api/v1/me/invitations"))!
            .Single(i => i.SellerId == shop.Store.SellerId);
        (await courierMe.PostAsync($"/api/v1/me/invitations/{courierInv.Id}/accept", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var courierRenewed = await TestMarket.Renew(api, courierTokens.RefreshToken, "courier");

        const string unregisteredToken = "ExponentPushToken[rn-rt-07-dead]";
        (await courierMe.PutAsJsonAsync("/api/v1/me/devices/dev-dead/push-token", new { platform = "android", token = unregisteredToken })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var outbox = api.Services.GetRequiredService<SimulatedPushOutbox>();
        outbox.MarkUnregistered(unregisteredToken);

        await using var courierHub = await ConnectAsync(courierRenewed.AccessToken);
        var assignedEvt = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        courierHub.On<JsonElement>(RealtimeEvents.CourierAssigned, payload => assignedEvt.TrySetResult(payload));

        (await OrderingTests.Put(consumer, shop.Calabresa)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await OrderingTests.Put(consumer, shop.Marguerita)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var order = await OrderingTests.Place(consumer, await TestMarket.Address(consumer), "cash_on_delivery");
        (await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/accept", new { })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await shop.Store.Owner.PostAsync($"/api/v1/seller/orders/{order.Id}/ready", null)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var assignReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/seller/orders/{order.Id}/courier") { Content = JsonContent.Create(new { courierAccountId = courierTokens.AccountId }) };
        assignReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await shop.Store.Owner.SendAsync(assignReq)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await FlushOutboxesAsync();

        var evt = await assignedEvt.Task.WaitAsync(TimeSpan.FromSeconds(2));
        evt.GetProperty("orderId").GetGuid().ShouldBe(order.Id);

        // Push de aceite não foi enviado ao consumidor que desligou order_accepted.
        outbox.Sent.ShouldNotContain(m => m.Tokens.Contains(consumerPush) && m.Data != null && m.Data.GetValueOrDefault("type") == NotificationTypes.OrderAccepted);

        // RN-RT-07: token marcado como "não registrado" foi removido do banco.
        await using var scope = api.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<INotificationsStore>();
        (await store.FindTokenAsync(courierTokens.AccountId, "dev-dead", CancellationToken.None)).ShouldBeNull();
    }
}
