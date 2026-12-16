using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Ads.Application;
using Mawi.Market.Modules.Ads.Contracts;
using Mawi.Market.Modules.Ads.Infrastructure.Persistence;
using Mawi.Market.Modules.Audit.Infrastructure.Persistence;
using Mawi.Market.Modules.Chat.Application;
using Mawi.Market.Modules.Chat.Infrastructure.Persistence;
using Mawi.Market.Modules.Listings.Application;
using Mawi.Market.Modules.Listings.Infrastructure.Persistence;
using Mawi.Market.Modules.Search.Application;
using Mawi.Market.Modules.Taxonomy.Application;
using Mawi.Market.Modules.Trust.Application;
using Mawi.Market.Modules.Trust.Contracts;
using Mawi.Market.Modules.Trust.Infrastructure.Persistence;
using Shouldly;
using SkiaSharp;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>Critérios de aceite da SPEC-ADS-001 (F4-BE-05 — Módulo ads: destaques e Plano Profissional).</summary>
[Collection(ApiCollection.Name)]
public sealed class AdsTests(ApiFactory api)
{
    private static async Task<Guid> CategoryIdAsync(ApiFactory api, string name)
    {
        var nodes = (await api.CreateClient().GetFromJsonAsync<List<CategoryNodeDto>>("/api/v1/public/categories?vertical=classifieds"))!;
        return nodes.SelectMany(n => n.Children.Prepend(n)).First(n => n.Name == name).Id;
    }

    private static byte[] MakePng(byte r, byte g, byte b)
    {
        using var bmp = new SKBitmap(32, 32);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(new SKColor(r, g, b));
        }

        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }

    private static async Task<MyListingDto> CreateAndPublishAsync(
        HttpClient owner,
        Guid categoryId,
        string title,
        long priceCents,
        byte colorSeed)
    {
        var create = await owner.PostAsJsonAsync("/api/v1/me/listings", new
        {
            categoryId,
            title,
            description = $"{title} em excelente estado de conservação para testes do módulo ads.",
            priceCents,
            condition = "like_new",
            acceptsTrade = false,
            attributes = new Dictionary<string, string>(),
            city = "Cidade Exemplo",
            state = "SP",
            district = "Centro",
        });
        create.StatusCode.ShouldBe(HttpStatusCode.Created, await create.Content.ReadAsStringAsync());
        var draft = (await create.Content.ReadFromJsonAsync<MyListingDto>())!;

        using var form = new MultipartFormDataContent();
        var bytes = MakePng(colorSeed, (byte)((colorSeed + 70) % 255), (byte)((colorSeed + 140) % 255));
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(content, "file", "foto.png");
        (await owner.PostAsync($"/api/v1/me/listings/{draft.Id}/photos", form)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var pub = await owner.PostAsync($"/api/v1/me/listings/{draft.Id}/publish", null);
        pub.StatusCode.ShouldBe(HttpStatusCode.OK, await pub.Content.ReadAsStringAsync());
        return (await pub.Content.ReadFromJsonAsync<MyListingDto>())!;
    }

    private async Task DrainOutboxAsync<TContext>() where TContext : ModuleDbContext
    {
        var scopes = api.Services.GetRequiredService<IServiceScopeFactory>();
        while (await OutboxProcessor<TContext>.ProcessBatchAsync(scopes, NullLogger.Instance, CancellationToken.None) > 0)
        {
        }
    }

    private static async Task<AdOrderDto> BuyAndConfirmAsync(HttpClient client, string packageCode, Guid? listingId = null)
    {
        var created = await client.PostAsJsonAsync("/api/v1/me/ads/orders", new { packageCode, listingId });
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var order = (await created.Content.ReadFromJsonAsync<AdOrderDto>())!;
        order.Status.ShouldBe("pending_payment");

        var confirmed = await client.PostAsync($"/api/v1/me/ads/orders/{order.Id}/confirm-simulated", null);
        confirmed.StatusCode.ShouldBe(HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync());
        return (await confirmed.Content.ReadFromJsonAsync<AdOrderDto>())!;
    }

    [Fact]
    public async Task CA_ADS_01_Destaque_categoria_ativa_por_7_dias_exibe_selo_e_sobe_ao_topo_RN_CLS_12()
    {
        await TestCities.ExampleCityOpen(api);
        var seller = await TestMarket.Consumer(api);
        var moveis = await CategoryIdAsync(api, "Móveis");
        var tag = $"Dst{Random.Shared.Next(1000, 9999)}";

        var older = await CreateAndPublishAsync(seller, moveis, $"Poltrona Reclinável {tag} A", 80_000, colorSeed: 12);
        await Task.Delay(1100);
        var newer = await CreateAndPublishAsync(seller, moveis, $"Poltrona Simples {tag} B", 90_000, colorSeed: 34);
        await DrainOutboxAsync<ListingsDbContext>();

        // Compra e confirma category_highlight no anúncio mais antigo
        var order = await BuyAndConfirmAsync(seller, "category_highlight", older.Id);
        order.Status.ShouldBe("active");
        order.DurationDays.ShouldBe(7);
        order.EndsAt.ShouldNotBeNull();
        (order.EndsAt!.Value - order.StartsAt!.Value).TotalDays.ShouldBeInRange(6.9, 7.1);

        await DrainOutboxAsync<ListingsDbContext>();

        // Busca retorna o destacado no topo com IsHighlighted = true (RN-CLS-12)
        var search = (await api.CreateClient().GetFromJsonAsync<ListingSearchResponseDto>($"/api/v1/public/search/listings?q={tag}&sort=recent"))!;
        search.Hits.Count.ShouldBeGreaterThanOrEqualTo(2);
        search.Hits[0].Id.ShouldBe(older.Id);
        search.Hits[0].IsHighlighted.ShouldBeTrue();
        search.Hits[0].BoostRank.ShouldBe(100);
        search.Hits.First(h => h.Id == newer.Id).IsHighlighted.ShouldBeFalse();

        // Detalhe público também exibe selo Destaque
        var detail = (await api.CreateClient().GetFromJsonAsync<PublicListingDetailDto>($"/api/v1/public/listings/{older.Slug}"))!;
        detail.IsHighlighted.ShouldBeTrue();
    }

    [Fact]
    public async Task CA_ADS_02_Vitrine_da_home_e_Subir_com_renovacao_paga()
    {
        await TestCities.ExampleCityOpen(api);
        var seller = await TestMarket.Consumer(api);
        var esportes = await CategoryIdAsync(api, "Esportes e lazer");

        var plans = (await api.CreateClient().GetFromJsonAsync<List<AdPlanDto>>("/api/v1/public/ads/plans"))!;
        plans.Count.ShouldBe(4);

        var listing = await CreateAndPublishAsync(seller, esportes, $"Prancha Stand Up {Random.Shared.Next(1000, 9999)}", 150_000, colorSeed: 55);

        // Vitrine da home (3 dias)
        var showcaseOrder = await BuyAndConfirmAsync(seller, "home_showcase", listing.Id);
        showcaseOrder.Status.ShouldBe("active");
        showcaseOrder.DurationDays.ShouldBe(3);

        var showcase = (await api.CreateClient().GetFromJsonAsync<List<ShowcaseListingDto>>("/api/v1/public/ads/showcase?city=Cidade%20Exemplo"))!;
        showcase.ShouldContain(s => s.ListingId == listing.Id);

        // Simula anúncio expirado após já ter gasto a renovação gratuita (RN-CLS-02)
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ListingsDbContext>();
            var entity = await db.Listings.SingleAsync(l => l.Id == listing.Id);
            entity.MarkExpired(DateTimeOffset.UtcNow.AddDays(-1));
            await db.SaveChangesAsync();
        }

        // Bump pago reativa e estende validade por +60 dias
        var bumpOrder = await BuyAndConfirmAsync(seller, "bump", listing.Id);
        bumpOrder.Status.ShouldBe("active");

        var mine = (await seller.GetFromJsonAsync<MyListingDto>($"/api/v1/me/listings/{listing.Id}"))!;
        mine.Status.ShouldBe("published");
        mine.ExpiresAt.ShouldNotBeNull();
        (mine.ExpiresAt!.Value - DateTimeOffset.UtcNow).TotalDays.ShouldBeGreaterThan(55);
    }

    [Fact]
    public async Task CA_ADS_03_Plano_profissional_amplia_limite_libera_RN_TNS_07_e_abre_estatisticas()
    {
        await TestCities.ExampleCityOpen(api);
        var seller = await TestMarket.Consumer(api);
        var buyer = await TestMarket.Consumer(api);
        var moveis = await CategoryIdAsync(api, "Móveis");

        // Sem plano Pro: estatísticas bloqueadas (403)
        (await seller.GetAsync("/api/v1/me/ads/stats")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // Assina Plano Profissional mensal
        var proOrder = await BuyAndConfirmAsync(seller, "pro_monthly");
        proOrder.Status.ShouldBe("active");

        var sub = (await seller.GetFromJsonAsync<ProSubscriptionDto>("/api/v1/me/ads/subscription"))!;
        sub.IsActive.ShouldBeTrue();
        sub.MaxPerCategory.ShouldBe(50);
        sub.MaxTotal.ShouldBe(200);

        // Usuário V0 (sem CPF) normalmente tem limite 2 por categoria raiz; com Pro publica 3 anúncios distintos na mesma categoria!
        var l1 = await CreateAndPublishAsync(seller, moveis, $"Armário Madeira Rústico {Random.Shared.Next(1000, 9999)}", 60_000, colorSeed: 101);
        await CreateAndPublishAsync(seller, moveis, $"Estante Livros Industrial {Random.Shared.Next(1000, 9999)}", 45_000, colorSeed: 121);
        await CreateAndPublishAsync(seller, moveis, $"Rack Televisão Branco {Random.Shared.Next(1000, 9999)}", 38_000, colorSeed: 141);

        // Detalhe público exibe selo profissional
        var detail = (await api.CreateClient().GetFromJsonAsync<PublicListingDetailDto>($"/api/v1/public/listings/{l1.Slug}"))!;
        detail.SellerIsProfessional.ShouldBeTrue();

        // Registra visualização + abertura de chat (lead) e valida painel de estatísticas
        (await api.CreateClient().PostAsync($"/api/v1/public/ads/listings/{l1.Id}/view", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var openChat = await buyer.PostAsJsonAsync("/api/v1/me/chat/conversations", new { listingId = l1.Id, initialMessage = "Tenho interesse!" });
        openChat.StatusCode.ShouldBe(HttpStatusCode.Created, await openChat.Content.ReadAsStringAsync());
        await DrainOutboxAsync<ChatDbContext>();

        var stats = (await seller.GetFromJsonAsync<AdStatsDto>("/api/v1/me/ads/stats"))!;
        stats.TotalViews.ShouldBeGreaterThanOrEqualTo(1);
        stats.TotalLeads.ShouldBeGreaterThanOrEqualTo(1);
        stats.Listings.ShouldContain(m => m.ListingId == l1.Id && m.ViewsCount >= 1 && m.LeadsCount >= 1);
    }

    [Fact]
    public async Task CA_ADS_04_Moderacao_cancela_destaque_sem_reembolso_e_erro_de_sistema_reembolsa_RN_CLS_13()
    {
        await TestCities.ExampleCityOpen(api);
        var seller = await TestMarket.Consumer(api);
        var reporter1 = await TestMarket.Consumer(api);
        var reporter2 = await TestMarket.Consumer(api);
        var reporter3 = await TestMarket.Consumer(api);
        var moveis = await CategoryIdAsync(api, "Móveis");

        // 1) Anúncio com vitrine atinge 3 denúncias, vai à fila e é recusado pela moderação -> cancelado SEM reembolso
        var l1 = await CreateAndPublishAsync(seller, moveis, $"Mesa Suspeita {Random.Shared.Next(1000, 9999)}", 40_000, colorSeed: 201);
        var order1 = await BuyAndConfirmAsync(seller, "home_showcase", l1.Id);

        (await reporter1.PostAsJsonAsync("/api/v1/trust/reports", new { targetType = "listing", targetId = l1.Id, reason = "scam", details = "Suspeita 1" }))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
        (await reporter2.PostAsJsonAsync("/api/v1/trust/reports", new { targetType = "listing", targetId = l1.Id, reason = "scam", details = "Suspeita 2" }))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
        (await reporter3.PostAsJsonAsync("/api/v1/trust/reports", new { targetType = "listing", targetId = l1.Id, reason = "scam", details = "Suspeita 3" }))
            .StatusCode.ShouldBe(HttpStatusCode.Created);

        var moderator = TestMarket.WithPermissions(api, TrustPermissions.Moderate, TrustPermissions.Manage);
        var cases = (await moderator.GetFromJsonAsync<List<ModerationCaseDto>>("/api/v1/admin/trust/cases?status=open"))!;
        var targetCase = cases.First(c => c.TargetId == l1.Id);
        (await moderator.PostAsJsonAsync($"/api/v1/admin/trust/cases/{targetCase.Id}/decide", new { action = "reject", reason = "Violação confirmada de regras" }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        await DrainOutboxAsync<TrustDbContext>();

        var myOrders = (await seller.GetFromJsonAsync<List<AdOrderDto>>("/api/v1/me/ads/orders"))!;
        var cancelled = myOrders.Single(o => o.Id == order1.Id);
        cancelled.Status.ShouldBe("cancelled_by_moderation");
        cancelled.RefundedAt.ShouldBeNull();

        var showcase = (await api.CreateClient().GetFromJsonAsync<List<ShowcaseListingDto>>("/api/v1/public/ads/showcase"))!;
        showcase.ShouldNotContain(s => s.ListingId == l1.Id);

        // 2) Estorno operacional por erro do sistema -> reembolsado e auditado
        var l2 = await CreateAndPublishAsync(seller, moveis, $"Aparador Sala {Random.Shared.Next(1000, 9999)}", 55_000, colorSeed: 222);
        var order2 = await BuyAndConfirmAsync(seller, "category_highlight", l2.Id);

        var adsAdmin = TestMarket.WithPermissions(api, AdsPermissions.Manage);
        var refundResp = await adsAdmin.PostAsJsonAsync($"/api/v1/admin/ads/orders/{order2.Id}/refund-system-error", new { reason = "Falha de indexação no sistema durante vigência" });
        refundResp.StatusCode.ShouldBe(HttpStatusCode.OK, await refundResp.Content.ReadAsStringAsync());
        var refunded = (await refundResp.Content.ReadFromJsonAsync<AdOrderDto>())!;
        refunded.Status.ShouldBe("refunded_system_error");
        refunded.RefundedAt.ShouldNotBeNull();

        await DrainOutboxAsync<AdsDbContext>();
        await using var auditScope = api.Services.CreateAsyncScope();
        var auditDb = auditScope.ServiceProvider.GetRequiredService<AuditDbContext>();
        var auditExists = await auditDb.AuditEntries.AnyAsync(a => a.EntityId == order2.Id && a.Action == "ads.refund_system_error");
        auditExists.ShouldBeTrue();
    }

    [Fact]
    public async Task CA_ADS_05_Isolamento_entre_anunciantes()
    {
        await TestCities.ExampleCityOpen(api);
        var userA = await TestMarket.Consumer(api);
        var userB = await TestMarket.Consumer(api);
        var esportes = await CategoryIdAsync(api, "Esportes e lazer");

        var listingB = await CreateAndPublishAsync(userB, esportes, $"Skate Longboard {Random.Shared.Next(1000, 9999)}", 32_000, colorSeed: 77);

        // A não pode comprar destaque no anúncio de B (404)
        var stealBuy = await userA.PostAsJsonAsync("/api/v1/me/ads/orders", new { packageCode = "bump", listingId = listingB.Id });
        stealBuy.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // B cria pedido; A não pode confirmar nem listar o pedido de B
        var createB = await userB.PostAsJsonAsync("/api/v1/me/ads/orders", new { packageCode = "bump", listingId = listingB.Id });
        createB.StatusCode.ShouldBe(HttpStatusCode.Created);
        var orderB = (await createB.Content.ReadFromJsonAsync<AdOrderDto>())!;

        (await userA.PostAsync($"/api/v1/me/ads/orders/{orderB.Id}/confirm-simulated", null)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var ordersA = (await userA.GetFromJsonAsync<List<AdOrderDto>>("/api/v1/me/ads/orders"))!;
        ordersA.ShouldNotContain(o => o.Id == orderB.Id);
    }
}
