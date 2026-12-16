using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Modules.Catalog.Application;
using Mawi.Market.Modules.Catalog.Infrastructure.Persistence;
using Mawi.Market.Modules.Search.Application;
using Mawi.Market.Modules.Search.Contracts;
using Mawi.Market.Modules.Taxonomy.Application;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>SPEC-SRC-001 (ADR-003) — busca de produtos e lojas no Typesense com typo tolerance, facetas, distância e Outbox.</summary>
[Collection(ApiCollection.Name)]
public sealed class SearchTests(ApiFactory api)
{
    private async Task<Guid> StoreCategoryId(string name = "Eletroportáteis") =>
        (await api.CreateClient().GetFromJsonAsync<List<CategoryNodeDto>>("/api/v1/public/categories?vertical=stores"))!
            .SelectMany(n => n.Children.Prepend(n))
            .First(n => n.Name == name)
            .Id;

    private async Task<ProductDto> CreatePublishedProductAsync(
        TestStore store,
        Guid categoryId,
        string name,
        string sku,
        string brand,
        long priceCents,
        int stockOnHand = 5)
    {
        var resp = await store.Owner.PostAsJsonAsync("/api/v1/seller/catalog/products", new
        {
            categoryId,
            name,
            description = $"{name} de alta qualidade para teste de busca",
            brand,
            weightGrams = 900,
            widthCm = 20,
            heightCm = 20,
            lengthCm = 20,
            attributes = new Dictionary<string, string>(),
            variants = new[]
            {
                new
                {
                    sku,
                    name = "Padrão",
                    options = new Dictionary<string, string> { ["cor"] = "Preto" },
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
        resp.StatusCode.ShouldBe(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        var prod = (await resp.Content.ReadFromJsonAsync<ProductDto>())!;
        (await store.Owner.PostAsync($"/api/v1/seller/catalog/products/{prod.Id}/publish", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        return prod;
    }

    private async Task ReindexAsync()
    {
        var op = TestMarket.WithPermissions(api, SearchPermissions.Reindex);
        var resp = await op.PostAsync("/api/v1/admin/search/reindex", null);
        resp.StatusCode.ShouldBe(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
    }

    private async Task DrainCatalogOutboxAsync()
    {
        await OutboxProcessor<CatalogDbContext>.ProcessBatchAsync(
            api.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger.Instance,
            CancellationToken.None);
    }

    [Fact]
    public async Task CA_SRC_01_Busca_por_texto_com_erro_de_digitacao_encontra_produto()
    {
        var store = await TestMarket.ApprovedStore(api);
        var eletro = await StoreCategoryId("Eletroportáteis");
        var product = await CreatePublishedProductAsync(store, eletro, "Ventilador Turbo Silencioso", "VENT-SRC-01", "BrisaMax", 14_990, 10);

        await ReindexAsync();

        // Busca com erro de digitação ("ventiladr") encontra o produto (ADR-003).
        var res = (await api.CreateClient().GetFromJsonAsync<ProductSearchResponseDto>("/api/v1/public/search/products?q=ventiladr"))!;
        res.Hits.ShouldContain(h => h.Id == product.Id && h.PriceCents == 14_990 && h.SellerSlug == store.Slug);

        // Autocompletar também retorna o produto.
        var suggest = (await api.CreateClient().GetFromJsonAsync<SearchSuggestDto>("/api/v1/public/search/suggest?q=ventila"))!;
        suggest.Items.ShouldContain(i => i.Kind == "product" && i.Id == product.Id);
    }

    [Fact]
    public async Task CA_SRC_02_Facetas_e_filtros_de_categoria_preco_e_estoque()
    {
        var store = await TestMarket.ApprovedStore(api);
        var eletro = await StoreCategoryId("Eletroportáteis");
        var utilidades = await StoreCategoryId("Utilidades domésticas");

        var tag = $"TagF{Random.Shared.Next(1000, 9999)}";
        var p1 = await CreatePublishedProductAsync(store, eletro, $"Liquidificador {tag}", $"LIQ-{tag}", $"MarcaAlpha{tag}", 12_000, stockOnHand: 4);
        var p2 = await CreatePublishedProductAsync(store, utilidades, $"Pote Hermético {tag}", $"POT-{tag}", $"MarcaBeta{tag}", 3_500, stockOnHand: 0);

        await ReindexAsync();

        // Sem inStockOnly, ambos aparecem (RN-MKT-01) e facetas refletem as duas categorias.
        var all = (await api.CreateClient().GetFromJsonAsync<ProductSearchResponseDto>($"/api/v1/public/search/products?q={tag}"))!;
        all.Total.ShouldBe(2);
        all.Hits.Single(h => h.Id == p1.Id).InStock.ShouldBeTrue();
        all.Hits.Single(h => h.Id == p2.Id).InStock.ShouldBeFalse();
        all.Facets.InStockCount.ShouldBe(1);
        all.Facets.Categories.ShouldContain(c => c.Value == "Eletroportáteis" && c.Count >= 1);
        all.Facets.Categories.ShouldContain(c => c.Value == "Utilidades domésticas" && c.Count >= 1);

        // Combinando categoria + faixa de preço + inStockOnly=true -> retorna apenas p1.
        var filtered = (await api.CreateClient().GetFromJsonAsync<ProductSearchResponseDto>(
            $"/api/v1/public/search/products?q={tag}&category={Uri.EscapeDataString("Eletroportáteis")}&minPriceCents=10000&maxPriceCents=15000&inStockOnly=true"))!;
        filtered.Hits.ShouldHaveSingleItem().Id.ShouldBe(p1.Id);
    }

    [Fact]
    public async Task CA_SRC_03_Filtro_e_ordenacao_por_distancia_em_km()
    {
        // Loja perto (-22.3210, -49.0720) e loja longe (~15 km ao norte: -22.1850, -49.0720).
        var nearStore = await TestMarket.ApprovedStore(api, withDeliveryArea: true);
        var farStore = await TestMarket.ApprovedStore(api, withDeliveryArea: false);
        (await farStore.Owner.PutAsJsonAsync("/api/v1/seller/delivery-zones", new
        {
            originLatitude = -22.1850,
            originLongitude = -49.0720,
            bands = new object[] { new { kind = "radius", radiusKm = 3.0, feeCents = 600L, etaMinutes = 40 } },
        })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var tag = $"Geo{Random.Shared.Next(1000, 9999)}";
        var cat = await StoreCategoryId("Utilidades domésticas");
        var nearProd = await CreatePublishedProductAsync(nearStore, cat, $"Luminária Perto {tag}", $"LUM-N-{tag}", "Luz", 5_000, 5);
        var farProd = await CreatePublishedProductAsync(farStore, cat, $"Luminária Longe {tag}", $"LUM-F-{tag}", "Luz", 5_000, 5);

        await ReindexAsync();

        // Raio de 5 km a partir da origem da loja perto -> retorna apenas nearProd com distanceKm <= 1.
        var nearOnly = (await api.CreateClient().GetFromJsonAsync<ProductSearchResponseDto>(
            $"/api/v1/public/search/products?q={tag}&lat=-22.3210&lng=-49.0720&radiusKm=5&sort=distance"))!;
        var hit = nearOnly.Hits.ShouldHaveSingleItem();
        hit.Id.ShouldBe(nearProd.Id);
        hit.DistanceKm.ShouldNotBeNull();
        hit.DistanceKm!.Value.ShouldBeLessThanOrEqualTo(0.5);

        // Raio de 25 km -> retorna ambos ordenados por distância (perto primeiro, longe depois).
        var both = (await api.CreateClient().GetFromJsonAsync<ProductSearchResponseDto>(
            $"/api/v1/public/search/products?q={tag}&lat=-22.3210&lng=-49.0720&radiusKm=25&sort=distance"))!;
        both.Hits.Count.ShouldBe(2);
        both.Hits[0].Id.ShouldBe(nearProd.Id);
        both.Hits[1].Id.ShouldBe(farProd.Id);
        both.Hits[1].DistanceKm!.Value.ShouldBeGreaterThan(10.0);
    }

    [Fact]
    public async Task CA_SRC_04_Sincronizacao_por_eventos_atualiza_e_remove_produto_despublicado()
    {
        var store = await TestMarket.ApprovedStore(api);
        var cat = await StoreCategoryId("Utilidades domésticas");
        var tag = $"Sync{Random.Shared.Next(1000, 9999)}";

        // Publica produto -> drena Outbox de Catalog (SEM chamar reindex completo!) -> já aparece na busca!
        var product = await CreatePublishedProductAsync(store, cat, $"Cafeteira Italiana {tag}", $"CAF-{tag}", "Aroma", 8_900, stockOnHand: 3);
        await DrainCatalogOutboxAsync();

        var found = (await api.CreateClient().GetFromJsonAsync<ProductSearchResponseDto>($"/api/v1/public/search/products?q={tag}"))!;
        found.Hits.ShouldHaveSingleItem().InStock.ShouldBeTrue();

        // Zera estoque -> drena Outbox -> inStock vira false na busca.
        var variantId = product.Variants.Single().Id;
        (await store.Owner.PatchAsJsonAsync($"/api/v1/seller/catalog/products/{product.Id}/variants/{variantId}/stock", new { stockOnHand = 0 }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        await DrainCatalogOutboxAsync();

        var outOfStock = (await api.CreateClient().GetFromJsonAsync<ProductSearchResponseDto>($"/api/v1/public/search/products?q={tag}"))!;
        outOfStock.Hits.ShouldHaveSingleItem().InStock.ShouldBeFalse();

        // Despublica produto -> drena Outbox -> some imediatamente da busca.
        (await store.Owner.PostAsync($"/api/v1/seller/catalog/products/{product.Id}/deactivate", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await DrainCatalogOutboxAsync();

        var removed = (await api.CreateClient().GetFromJsonAsync<ProductSearchResponseDto>($"/api/v1/public/search/products?q={tag}"))!;
        removed.Hits.ShouldBeEmpty();
    }

    [Fact]
    public async Task CA_SRC_05_Reindexacao_completa_exige_permissao_e_reconstroi_indice()
    {
        // Consumidor comum ou operador sem search.reindex recebe 403.
        var consumer = await TestMarket.Consumer(api);
        (await consumer.PostAsync("/api/v1/admin/search/reindex", null)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var op = TestMarket.WithPermissions(api, SearchPermissions.Reindex);
        var resp = await op.PostAsync("/api/v1/admin/search/reindex", null);
        resp.StatusCode.ShouldBe(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        var summary = (await resp.Content.ReadFromJsonAsync<ReindexResultDto>())!;
        summary.StoresIndexed.ShouldBeGreaterThanOrEqualTo(0);
        summary.DurationMs.ShouldBeGreaterThanOrEqualTo(0);

        // Busca de lojas funciona normalmente após reindexação.
        var stores = (await api.CreateClient().GetFromJsonAsync<StoreSearchResponseDto>("/api/v1/public/search/stores"))!;
        stores.Total.ShouldBe(summary.StoresIndexed);
    }
}
