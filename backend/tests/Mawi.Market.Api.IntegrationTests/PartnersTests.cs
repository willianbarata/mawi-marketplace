using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Modules.Catalog.Application;
using Mawi.Market.Modules.Catalog.Contracts;
using Mawi.Market.Modules.Ordering.Application;
using Mawi.Market.Modules.Ordering.Contracts;
using Mawi.Market.Modules.Ordering.Infrastructure.Persistence;
using Mawi.Market.Modules.Partners.Application;
using Mawi.Market.Modules.Partners.Contracts;
using Mawi.Market.Modules.Partners.Domain;
using Mawi.Market.Modules.Payments.Application;
using Mawi.Market.Modules.Taxonomy.Application;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>SPEC-PRT-001 (F3-BE-04) — API de Parceiros: aplicações, OAuth PKCE, escopos, webhooks HMAC e regras RN-INT-01..03.</summary>
[Collection(ApiCollection.Name)]
public sealed class PartnersTests(ApiFactory api)
{
    private const string RedirectUri = "http://localhost:4999/oauth/callback";

    private async Task<Guid> StoreCategoryId(string name = "Utilidades domésticas") =>
        (await api.CreateClient().GetFromJsonAsync<List<CategoryNodeDto>>("/api/v1/public/categories?vertical=stores"))!
            .SelectMany(n => n.Children.Prepend(n))
            .First(n => n.Name == name)
            .Id;

    private async Task<PartnerAppCreatedDto> CreateAppAsync(string slugSuffix, string[] scopes, string? webhookUrl = null)
    {
        var admin = TestMarket.WithPermissions(api, PartnersPermissions.Manage);
        var resp = await admin.PostAsJsonAsync("/api/v1/admin/partners/applications", new
        {
            name = $"ERP Integrador {slugSuffix}",
            slug = $"erp-{slugSuffix}-{Guid.NewGuid():N}"[..36],
            description = "Conector de teste",
            redirectUris = new[] { RedirectUri },
            allowedScopes = scopes,
            webhookUrl,
        });
        resp.StatusCode.ShouldBe(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        return (await resp.Content.ReadFromJsonAsync<PartnerAppCreatedDto>())!;
    }

    private static (string Verifier, string Challenge) NewPkce()
    {
        var verifier = "verifier_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var challenge = PartnerCrypto.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return (verifier, challenge);
    }

    private async Task<OAuthTokenResponseDto> ConnectStoreAsync(TestStore store, PartnerAppCreatedDto app, string scope)
    {
        var (verifier, challenge) = NewPkce();
        var authResp = await store.Owner.PostAsJsonAsync("/api/v1/seller/partners/oauth/authorize", new
        {
            clientId = app.Application.ClientId,
            redirectUri = RedirectUri,
            scope,
            state = "st-123",
            codeChallenge = challenge,
            codeChallengeMethod = "S256",
        });
        authResp.StatusCode.ShouldBe(HttpStatusCode.OK, await authResp.Content.ReadAsStringAsync());
        var auth = (await authResp.Content.ReadFromJsonAsync<OAuthAuthorizeResultDto>())!;

        var tokenResp = await api.CreateClient().PostAsJsonAsync("/api/v1/partners/oauth/token", new
        {
            grantType = "authorization_code",
            clientId = app.Application.ClientId,
            clientSecret = app.ClientSecret,
            code = auth.Code,
            redirectUri = RedirectUri,
            codeVerifier = verifier,
            refreshToken = (string?)null,
        });
        tokenResp.StatusCode.ShouldBe(HttpStatusCode.OK, await tokenResp.Content.ReadAsStringAsync());
        return (await tokenResp.Content.ReadFromJsonAsync<OAuthTokenResponseDto>())!;
    }

    private HttpClient PartnerClient(string accessToken)
    {
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private static async Task<HttpResponseMessage> PostIdempotentAsync(HttpClient client, string path, object body, string? key = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body),
        };
        req.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return await client.SendAsync(req);
    }

    private async Task DrainOrderingOutboxAsync()
    {
        var scopes = api.Services.GetRequiredService<IServiceScopeFactory>();
        while (await OutboxProcessor<OrderingDbContext>.ProcessBatchAsync(scopes, NullLogger.Instance, CancellationToken.None) > 0)
        {
        }
    }

    private async Task<OrderDto> PlaceAndPayRetailOrderAsync(TestStore store, Guid productId, Guid variantId)
    {
        var consumer = await TestMarket.Consumer(api);
        var addressId = await TestMarket.Address(consumer);
        (await consumer.PutAsJsonAsync("/api/v1/me/market/cart/lines", new { productId, variantId, quantity = 1 }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/me/checkouts")
        {
            Content = JsonContent.Create(new { addressId, paymentMethod = "pix" }),
        };
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var placed = await consumer.SendAsync(req);
        placed.StatusCode.ShouldBe(HttpStatusCode.Created, await placed.Content.ReadAsStringAsync());
        var checkout = (await placed.Content.ReadFromJsonAsync<PlacedCheckoutDto>())!;

        using var payReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/me/checkouts/{checkout.CheckoutId}/payment")
        {
            Content = JsonContent.Create(new { cardToken = (string?)null }),
        };
        payReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var chargeResp = await consumer.SendAsync(payReq);
        chargeResp.StatusCode.ShouldBe(HttpStatusCode.Created, await chargeResp.Content.ReadAsStringAsync());
        var charge = (await chargeResp.Content.ReadFromJsonAsync<CheckoutPaymentDto>())!;

        (await api.CreateClient().PostAsync($"/api/v1/dev/payments/{charge.Id}/pay", null))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var orderId = checkout.Orders.Single().OrderId;
        return (await consumer.GetFromJsonAsync<OrderDto>($"/api/v1/me/orders/{orderId}"))!;
    }

    [Fact]
    public async Task CA_PRT_01_Backoffice_cadastra_rotaciona_e_audita_aplicacao_sem_vazar_segredo()
    {
        var noPerm = TestMarket.WithPermissions(api, "other.perm");
        (await noPerm.GetAsync("/api/v1/admin/partners/applications")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var created = await CreateAppAsync("ca01", [PartnerScopeNames.CatalogWrite, PartnerScopeNames.OrdersRead]);
        created.Application.ClientId.ShouldStartWith("mawi_app_");
        created.ClientSecret.ShouldStartWith("mawi_sec_");
        created.WebhookSecret.ShouldStartWith("whsec_");

        var admin = TestMarket.WithPermissions(api, PartnersPermissions.Manage);
        var listResp = await admin.GetAsync("/api/v1/admin/partners/applications");
        listResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var rawJson = await listResp.Content.ReadAsStringAsync();
        rawJson.ShouldContain(created.Application.ClientId);
        rawJson.ShouldNotContain(created.ClientSecret);
        rawJson.ShouldNotContain(created.WebhookSecret);

        var rotSecret = await admin.PostAsync($"/api/v1/admin/partners/applications/{created.Application.Id}/rotate-secret", null);
        rotSecret.StatusCode.ShouldBe(HttpStatusCode.OK);
        var rotated = (await rotSecret.Content.ReadFromJsonAsync<PartnerRotatedSecretDto>())!;
        rotated.ClientSecret.ShouldStartWith("mawi_sec_");
        rotated.ClientSecret.ShouldNotBe(created.ClientSecret);

        var rotWh = await admin.PostAsync($"/api/v1/admin/partners/applications/{created.Application.Id}/rotate-webhook-secret", null);
        rotWh.StatusCode.ShouldBe(HttpStatusCode.OK);
        var rotatedWh = (await rotWh.Content.ReadFromJsonAsync<PartnerRotatedWebhookSecretDto>())!;
        rotatedWh.WebhookSecret.ShouldNotBe(created.WebhookSecret);
        rotatedWh.PreviousValidUntil.ShouldNotBeNull();
    }

    [Fact]
    public async Task CA_PRT_02_OAuth_PKCE_emite_e_renova_tokens_e_recusa_verifier_invalido_ou_reuso()
    {
        var store = await TestMarket.ApprovedStore(api);
        var app = await CreateAppAsync("ca02", [PartnerScopeNames.CatalogRead, PartnerScopeNames.OrdersRead]);
        var (verifier, challenge) = NewPkce();

        var preview = await store.Owner.GetAsync(
            $"/api/v1/seller/partners/oauth/preview?clientId={Uri.EscapeDataString(app.Application.ClientId)}&redirectUri={Uri.EscapeDataString(RedirectUri)}&scope=catalog:read%20orders:read&state=xyz&codeChallenge={Uri.EscapeDataString(challenge)}&codeChallengeMethod=S256");
        preview.StatusCode.ShouldBe(HttpStatusCode.OK, await preview.Content.ReadAsStringAsync());
        var previewDto = (await preview.Content.ReadFromJsonAsync<OAuthConsentPreviewDto>())!;
        previewDto.Scopes.ShouldBe(["catalog:read", "orders:read"], ignoreOrder: true);

        var authResp = await store.Owner.PostAsJsonAsync("/api/v1/seller/partners/oauth/authorize", new
        {
            clientId = app.Application.ClientId,
            redirectUri = RedirectUri,
            scope = "catalog:read orders:read",
            state = "xyz",
            codeChallenge = challenge,
            codeChallengeMethod = "S256",
        });
        authResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var auth = (await authResp.Content.ReadFromJsonAsync<OAuthAuthorizeResultDto>())!;
        auth.RedirectUrl.ShouldContain("code=");
        auth.RedirectUrl.ShouldContain("state=xyz");

        // Verifier incorreto falha com 400
        var badVerifier = await api.CreateClient().PostAsJsonAsync("/api/v1/partners/oauth/token", new
        {
            grantType = "authorization_code",
            clientId = app.Application.ClientId,
            clientSecret = app.ClientSecret,
            code = auth.Code,
            redirectUri = RedirectUri,
            codeVerifier = verifier + "_wrong",
            refreshToken = (string?)null,
        });
        badVerifier.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Verifier válido emite tokens
        var okToken = await api.CreateClient().PostAsJsonAsync("/api/v1/partners/oauth/token", new
        {
            grantType = "authorization_code",
            clientId = app.Application.ClientId,
            clientSecret = app.ClientSecret,
            code = auth.Code,
            redirectUri = RedirectUri,
            codeVerifier = verifier,
            refreshToken = (string?)null,
        });
        okToken.StatusCode.ShouldBe(HttpStatusCode.OK, await okToken.Content.ReadAsStringAsync());
        var tokens = (await okToken.Content.ReadFromJsonAsync<OAuthTokenResponseDto>())!;
        tokens.AccessToken.ShouldStartWith("mpat_");
        tokens.RefreshToken.ShouldStartWith("mprt_");
        tokens.SellerId.ShouldBe(store.SellerId);

        // Renovação via refresh_token rotaciona ambos
        var refreshed = await api.CreateClient().PostAsJsonAsync("/api/v1/partners/oauth/token", new
        {
            grantType = "refresh_token",
            clientId = app.Application.ClientId,
            clientSecret = app.ClientSecret,
            code = (string?)null,
            redirectUri = (string?)null,
            codeVerifier = (string?)null,
            refreshToken = tokens.RefreshToken,
        });
        refreshed.StatusCode.ShouldBe(HttpStatusCode.OK);
        var tokens2 = (await refreshed.Content.ReadFromJsonAsync<OAuthTokenResponseDto>())!;
        tokens2.AccessToken.ShouldNotBe(tokens.AccessToken);
        tokens2.RefreshToken.ShouldNotBe(tokens.RefreshToken);

        // Reuso do authorization_code falha e revoga tokens ativos (RFC 6749 §10.5)
        var reuse = await api.CreateClient().PostAsJsonAsync("/api/v1/partners/oauth/token", new
        {
            grantType = "authorization_code",
            clientId = app.Application.ClientId,
            clientSecret = app.ClientSecret,
            code = auth.Code,
            redirectUri = RedirectUri,
            codeVerifier = verifier,
            refreshToken = (string?)null,
        });
        reuse.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await PartnerClient(tokens2.AccessToken).GetAsync("/api/v1/partners/v1/catalog/products"))
            .StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CA_PRT_03_API_parceiros_aplica_escopos_isolamento_entre_lojas_e_idempotencia()
    {
        var storeA = await TestMarket.ApprovedStore(api);
        var storeB = await TestMarket.ApprovedStore(api);
        var catId = await StoreCategoryId();

        var app = await CreateAppAsync("ca03", [PartnerScopeNames.CatalogWrite, PartnerScopeNames.OrdersRead, PartnerScopeNames.OrdersWrite]);
        var tokenOnlyCatalogA = await ConnectStoreAsync(storeA, app, PartnerScopeNames.CatalogWrite);
        var tokenOrdersB = await ConnectStoreAsync(storeB, app, $"{PartnerScopeNames.CatalogWrite} {PartnerScopeNames.OrdersRead}");

        var clientA = PartnerClient(tokenOnlyCatalogA.AccessToken);
        var clientB = PartnerClient(tokenOrdersB.AccessToken);

        // Sem Idempotency-Key em escrita -> 400
        var noIdemp = await clientA.PostAsJsonAsync("/api/v1/partners/v1/catalog/products/upsert", new
        {
            categoryId = catId,
            name = "Cafeteira Inox",
            weightGrams = 800,
            widthCm = 20,
            heightCm = 25,
            lengthCm = 20,
            variants = new[] { new { sku = "CAF-A-1", name = "110V", priceCents = 12900L, stockOnHand = 5, active = true } },
            publish = true,
        });
        noIdemp.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Com Idempotency-Key -> cria e segunda chamada repete resposta
        var bodyA = new
        {
            categoryId = catId,
            name = "Cafeteira Inox",
            weightGrams = 800,
            widthCm = 20,
            heightCm = 25,
            lengthCm = 20,
            variants = new[] { new { sku = "CAF-A-1", name = "110V", priceCents = 12900L, stockOnHand = 5, active = true } },
            publish = true,
        };
        var key = Guid.NewGuid().ToString();
        var first = await PostIdempotentAsync(clientA, "/api/v1/partners/v1/catalog/products/upsert", bodyA, key);
        first.StatusCode.ShouldBe(HttpStatusCode.OK, await first.Content.ReadAsStringAsync());
        var prodA = (await first.Content.ReadFromJsonAsync<PartnerProductSnapshot>())!;

        var second = await PostIdempotentAsync(clientA, "/api/v1/partners/v1/catalog/products/upsert", bodyA, key);
        second.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.Headers.Contains("Idempotent-Replayed").ShouldBeTrue();
        (await second.Content.ReadFromJsonAsync<PartnerProductSnapshot>())!.Id.ShouldBe(prodA.Id);

        // Token de A sem orders:read -> 403
        (await clientA.GetAsync("/api/v1/partners/v1/orders")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // Pedido na loja A não pode ser visto pelo token da loja B (isolamento)
        var orderA = await PlaceAndPayRetailOrderAsync(storeA, prodA.Id, prodA.Variants.Single().Id);
        (await clientB.GetAsync($"/api/v1/partners/v1/orders/{orderA.Id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CA_PRT_04_Catalogo_fica_somente_leitura_no_Portal_quando_integrado_e_parceiro_atualiza()
    {
        var store = await TestMarket.ApprovedStore(api);
        var catId = await StoreCategoryId();
        var app = await CreateAppAsync("ca04", [PartnerScopeNames.CatalogWrite, PartnerScopeNames.StockWrite]);
        var tokens = await ConnectStoreAsync(store, app, $"{PartnerScopeNames.CatalogWrite} {PartnerScopeNames.StockWrite}");

        // Tentativa manual pelo Portal -> 409 catalog.managed_by_partner (RN-INT-01)
        var portalCreate = await store.Owner.PostAsJsonAsync("/api/v1/seller/catalog/products", new
        {
            categoryId = catId,
            name = "Bloqueado Portal",
            weightGrams = 300,
            widthCm = 10,
            heightCm = 10,
            lengthCm = 10,
            variants = new[] { new { sku = "PORTAL-1", name = "Único", priceCents = 4900L, stockOnHand = 4, active = true } },
        });
        portalCreate.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await portalCreate.Content.ReadAsStringAsync()).ShouldContain("catalog.managed_by_partner");

        // Parceiro cria e atualiza estoque com sucesso
        var partner = PartnerClient(tokens.AccessToken);
        var upserted = await PostIdempotentAsync(partner, "/api/v1/partners/v1/catalog/products/upsert", new
        {
            categoryId = catId,
            name = "Panela Pressão 4L",
            weightGrams = 1500,
            widthCm = 25,
            heightCm = 22,
            lengthCm = 35,
            variants = new[] { new { sku = "PAN-4L", name = "4L", priceCents = 15900L, stockOnHand = 3, active = true } },
            publish = true,
        });
        upserted.StatusCode.ShouldBe(HttpStatusCode.OK, await upserted.Content.ReadAsStringAsync());
        var prod = (await upserted.Content.ReadFromJsonAsync<PartnerProductSnapshot>())!;
        prod.Status.ShouldBe("active");

        using var stockReq = new HttpRequestMessage(HttpMethod.Patch, "/api/v1/partners/v1/catalog/stock")
        {
            Content = JsonContent.Create(new { items = new[] { new { sku = "PAN-4L", stockOnHand = 12 } } }),
        };
        stockReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var stockResp = await partner.SendAsync(stockReq);
        stockResp.StatusCode.ShouldBe(HttpStatusCode.OK, await stockResp.Content.ReadAsStringAsync());
        (await stockResp.Content.ReadFromJsonAsync<PartnerStockBatchResult>())!.Updated.ShouldBe(1);

        // Portal ainda consegue LER os produtos normalmente e bloquear ajuste manual de estoque
        var portalList = await store.Owner.GetFromJsonAsync<List<ProductDto>>("/api/v1/seller/catalog/products");
        portalList!.Single(p => p.Id == prod.Id).Variants.Single().StockOnHand.ShouldBe(12);

        var portalStock = await store.Owner.PatchAsJsonAsync(
            $"/api/v1/seller/catalog/products/{prod.Id}/variants/{prod.Variants.Single().Id}/stock",
            new { stockOnHand = 99 });
        portalStock.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task CA_PRT_05_Webhook_assinado_HMAC_reenvia_em_falha_e_aparece_no_painel()
    {
        await using var receiver = new LocalWebhookReceiver(failFirstCount: 1);
        var store = await TestMarket.ApprovedStore(api);
        var catId = await StoreCategoryId();
        var app = await CreateAppAsync("ca05", [PartnerScopeNames.CatalogWrite, PartnerScopeNames.OrdersRead, PartnerScopeNames.OrdersWrite], receiver.Url);
        var tokens = await ConnectStoreAsync(store, app, $"{PartnerScopeNames.CatalogWrite} {PartnerScopeNames.OrdersRead} {PartnerScopeNames.OrdersWrite}");

        var partner = PartnerClient(tokens.AccessToken);
        var prodResp = await PostIdempotentAsync(partner, "/api/v1/partners/v1/catalog/products/upsert", new
        {
            categoryId = catId,
            name = "Liquidificador Turbo",
            weightGrams = 1200,
            widthCm = 20,
            heightCm = 35,
            lengthCm = 20,
            variants = new[] { new { sku = "LIQ-1", name = "220V", priceCents = 17900L, stockOnHand = 5, active = true } },
            publish = true,
        });
        var prod = (await prodResp.Content.ReadFromJsonAsync<PartnerProductSnapshot>())!;

        var order = await PlaceAndPayRetailOrderAsync(store, prod.Id, prod.Variants.Single().Id);
        await DrainOrderingOutboxAsync();

        var admin = TestMarket.WithPermissions(api, PartnersPermissions.Manage);
        // 1ª tentativa -> receptor retorna 500 -> entrega fica Pending com tentativa registrada
        var run1 = await admin.PostAsync("/api/v1/admin/partners/webhooks/process", null);
        run1.StatusCode.ShouldBe(HttpStatusCode.OK, await run1.Content.ReadAsStringAsync());

        var deliveries1 = await store.Owner.GetFromJsonAsync<List<WebhookDeliveryDto>>("/api/v1/seller/partners/webhooks");
        var orderCreated = deliveries1!.First(d => d.EventType == "order.created" && d.ReferenceOrderId == order.Id);
        orderCreated.Status.ShouldBe("pending");
        orderCreated.LastHttpStatus.ShouldBe(500);
        orderCreated.AttemptCount.ShouldBe(1);

        // Reenvio manual pelo painel do Portal -> 2ª tentativa recebe 200 e assinatura HMAC-SHA256 válida
        var retry = await store.Owner.PostAsync($"/api/v1/seller/partners/webhooks/{orderCreated.Id}/retry", null);
        retry.StatusCode.ShouldBe(HttpStatusCode.OK);

        var run2 = await admin.PostAsync("/api/v1/admin/partners/webhooks/process", null);
        run2.StatusCode.ShouldBe(HttpStatusCode.OK);

        var deliveries2 = await store.Owner.GetFromJsonAsync<List<WebhookDeliveryDto>>("/api/v1/seller/partners/webhooks");
        var delivered = deliveries2!.Single(d => d.Id == orderCreated.Id);
        delivered.Status.ShouldBe("delivered");
        delivered.LastHttpStatus.ShouldBe(200);

        var received = receiver.Received.Last(r => r.EventType == "order.created");
        PartnerCrypto.VerifyWebhookSignature(app.WebhookSecret, received.Signature, received.Body, DateTimeOffset.UtcNow).ShouldBeTrue();
        received.Body.ShouldContain(order.Id.ToString());
    }

    [Fact]
    public async Task CA_PRT_06_Pedido_sinaliza_fallback_no_Portal_quando_integrador_nao_aceita()
    {
        await using var receiver = new LocalWebhookReceiver(failFirstCount: 5);
        var store = await TestMarket.ApprovedStore(api);
        var catId = await StoreCategoryId();
        var app = await CreateAppAsync("ca06", [PartnerScopeNames.CatalogWrite, PartnerScopeNames.OrdersWrite], receiver.Url);
        var tokens = await ConnectStoreAsync(store, app, $"{PartnerScopeNames.CatalogWrite} {PartnerScopeNames.OrdersWrite}");

        var partner = PartnerClient(tokens.AccessToken);
        var prodResp = await PostIdempotentAsync(partner, "/api/v1/partners/v1/catalog/products/upsert", new
        {
            categoryId = catId,
            name = "Sanduicheira Grill",
            weightGrams = 900,
            widthCm = 22,
            heightCm = 12,
            lengthCm = 24,
            variants = new[] { new { sku = "SAND-1", name = "Preta", priceCents = 8900L, stockOnHand = 5, active = true } },
            publish = true,
        });
        var prod = (await prodResp.Content.ReadFromJsonAsync<PartnerProductSnapshot>())!;

        var order = await PlaceAndPayRetailOrderAsync(store, prod.Id, prod.Variants.Single().Id);
        await DrainOrderingOutboxAsync();

        // Despacha webhook (falha 500) -> RN-INT-02 sinaliza PartnerFallback = true no Portal
        var admin = TestMarket.WithPermissions(api, PartnersPermissions.Manage);
        (await admin.PostAsync("/api/v1/admin/partners/webhooks/process", null)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var sellerOrders = await store.Owner.GetFromJsonAsync<List<SellerOrderDto>>("/api/v1/seller/orders");
        var pending = sellerOrders!.Single(o => o.Id == order.Id);
        pending.PartnerFallback.ShouldBeTrue();

        // Lojista aceita manualmente no Portal sem perder a venda
        var accept = await store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/accept", new { prepMinutes = 20 });
        accept.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await accept.Content.ReadFromJsonAsync<SellerOrderDto>())!.Status.ShouldBe(OrderStatuses.Accepted);
    }

    [Fact]
    public async Task CA_PRT_07_Desvincular_revoga_tokens_na_hora_cancela_webhooks_e_mantem_catalogo()
    {
        var store = await TestMarket.ApprovedStore(api);
        var catId = await StoreCategoryId();
        var app = await CreateAppAsync("ca07", [PartnerScopeNames.CatalogWrite, PartnerScopeNames.OrdersRead, PartnerScopeNames.OrdersWrite], "http://127.0.0.1:1/unreachable");
        var tokens = await ConnectStoreAsync(store, app, $"{PartnerScopeNames.CatalogWrite} {PartnerScopeNames.OrdersRead} {PartnerScopeNames.OrdersWrite}");

        var partner = PartnerClient(tokens.AccessToken);
        var prodResp = await PostIdempotentAsync(partner, "/api/v1/partners/v1/catalog/products/upsert", new
        {
            categoryId = catId,
            name = "Batedeira Planetária",
            weightGrams = 2100,
            widthCm = 30,
            heightCm = 32,
            lengthCm = 22,
            variants = new[] { new { sku = "BAT-1", name = "Branca", priceCents = 24900L, stockOnHand = 4, active = true } },
            publish = true,
        });
        var prod = (await prodResp.Content.ReadFromJsonAsync<PartnerProductSnapshot>())!;

        // Cria pedido para gerar webhook pendente antes da revogação
        await PlaceAndPayRetailOrderAsync(store, prod.Id, prod.Variants.Single().Id);
        await DrainOrderingOutboxAsync();

        var conns = await store.Owner.GetFromJsonAsync<List<StoreConnectionDto>>("/api/v1/seller/partners/connections");
        var conn = conns!.Single(c => c.ApplicationId == app.Application.Id && c.Status == "active");

        // Dono revoga no Portal (RN-INT-03)
        (await store.Owner.DeleteAsync($"/api/v1/seller/partners/connections/{conn.Id}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // Token de acesso e refresh são invalidados imediatamente
        (await partner.GetAsync("/api/v1/partners/v1/catalog/products")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        var refreshResp = await api.CreateClient().PostAsJsonAsync("/api/v1/partners/oauth/token", new
        {
            grantType = "refresh_token",
            clientId = app.Application.ClientId,
            clientSecret = app.ClientSecret,
            code = (string?)null,
            redirectUri = (string?)null,
            codeVerifier = (string?)null,
            refreshToken = tokens.RefreshToken,
        });
        refreshResp.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Webhooks pendentes foram cancelados
        var deliveries = await store.Owner.GetFromJsonAsync<List<WebhookDeliveryDto>>("/api/v1/seller/partners/webhooks");
        deliveries!.ShouldAllBe(d => d.Status == "cancelled");

        // Catálogo permanece publicado no marketplace e volta a ser editável no Portal
        var portalProducts = await store.Owner.GetFromJsonAsync<List<ProductDto>>("/api/v1/seller/catalog/products");
        portalProducts!.ShouldContain(p => p.Id == prod.Id && p.Status == "active");

        var adjustAfterRevoke = await store.Owner.PatchAsJsonAsync(
            $"/api/v1/seller/catalog/products/{prod.Id}/variants/{prod.Variants.Single().Id}/stock",
            new { stockOnHand = 10 });
        adjustAfterRevoke.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private sealed record ReceivedWebhook(string EventType, string DeliveryId, string Timestamp, string Signature, string Body);

    private sealed class LocalWebhookReceiver : IAsyncDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;
        private int _failRemaining;

        public LocalWebhookReceiver(int failFirstCount)
        {
            _failRemaining = failFirstCount;
            using var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            Url = $"http://127.0.0.1:{port}/webhook/";
            _listener.Prefixes.Add(Url);
            _listener.Start();
            _loop = Task.Run(AcceptLoopAsync);
        }

        public string Url { get; }

        public ConcurrentQueue<ReceivedWebhook> Received { get; } = new();

        private async Task AcceptLoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    var ctx = await _listener.GetContextAsync().WaitAsync(_cts.Token);
                    using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                    var body = await reader.ReadToEndAsync();
                    Received.Enqueue(new ReceivedWebhook(
                        ctx.Request.Headers["X-Mawi-Event"] ?? string.Empty,
                        ctx.Request.Headers["X-Mawi-Delivery"] ?? string.Empty,
                        ctx.Request.Headers["X-Mawi-Timestamp"] ?? string.Empty,
                        ctx.Request.Headers["X-Mawi-Signature"] ?? string.Empty,
                        body));

                    var shouldFail = Interlocked.Decrement(ref _failRemaining) >= 0;
                    ctx.Response.StatusCode = shouldFail ? 500 : 200;
                    var reply = Encoding.UTF8.GetBytes(shouldFail ? "temporary error" : "ok");
                    await ctx.Response.OutputStream.WriteAsync(reply);
                    ctx.Response.Close();
                }
                catch
                {
                    break;
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _cts.CancelAsync();
            _listener.Stop();
            _listener.Close();
            try
            {
                await _loop;
            }
            catch
            {
                // encerramento esperado
            }

            _cts.Dispose();
        }
    }
}
