using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Modules.Listings.Application;
using Mawi.Market.Modules.Listings.Infrastructure.Persistence;
using Mawi.Market.Modules.Notifications.Contracts;
using Mawi.Market.Modules.Notifications.Infrastructure;
using Mawi.Market.Modules.Search.Application;
using Mawi.Market.Modules.Search.Contracts;
using Mawi.Market.Modules.Taxonomy.Application;
using Shouldly;
using SkiaSharp;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>Critérios de aceite da SPEC-CLS-002 (F4-BE-04 — Busca do Desapega, favoritos e alertas de busca salva).</summary>
[Collection(ApiCollection.Name)]
public sealed class ClassifiedsSearchTests(ApiFactory api)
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
        Dictionary<string, string>? attributes = null,
        string city = "Cidade Exemplo",
        string district = "Centro",
        double? lat = -22.32,
        double? lng = -49.07,
        byte colorSeed = 100)
    {
        var create = await owner.PostAsJsonAsync("/api/v1/me/listings", new
        {
            categoryId,
            title,
            description = $"{title} em excelente estado de conservação para testes de busca.",
            priceCents,
            condition = "like_new",
            acceptsTrade = true,
            attributes = attributes ?? new Dictionary<string, string>(),
            city,
            state = "SP",
            district,
            latitude = lat,
            longitude = lng,
        });
        create.StatusCode.ShouldBe(HttpStatusCode.Created, await create.Content.ReadAsStringAsync());
        var draft = (await create.Content.ReadFromJsonAsync<MyListingDto>())!;

        using var form = new MultipartFormDataContent();
        var bytes = MakePng(colorSeed, (byte)((colorSeed + 60) % 255), (byte)((colorSeed + 120) % 255));
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(content, "file", "foto.png");
        (await owner.PostAsync($"/api/v1/me/listings/{draft.Id}/photos", form)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var pub = await owner.PostAsync($"/api/v1/me/listings/{draft.Id}/publish", null);
        pub.StatusCode.ShouldBe(HttpStatusCode.OK, await pub.Content.ReadAsStringAsync());
        return (await pub.Content.ReadFromJsonAsync<MyListingDto>())!;
    }

    private async Task DrainListingsOutboxAsync()
    {
        var scopeFactory = api.Services.GetRequiredService<IServiceScopeFactory>();
        while (await OutboxProcessor<ListingsDbContext>.ProcessBatchAsync(scopeFactory, NullLogger.Instance, CancellationToken.None) > 0)
        {
        }
    }

    private static async Task RegisterPushTokenAsync(HttpClient client, string token)
    {
        var resp = await client.PutAsJsonAsync($"/api/v1/me/devices/dev-{Guid.NewGuid():N}/push-token", new
        {
            platform = "web",
            token,
        });
        resp.StatusCode.ShouldBe(HttpStatusCode.NoContent, await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task CA_CLS2_01_Busca_com_erro_de_digitacao_atributos_distancia_e_exclusao_de_pausados()
    {
        await TestCities.ExampleCityOpen(api);
        var seller = await TestMarket.Consumer(api);
        var eletronicos = await CategoryIdAsync(api, "Celulares e eletrônicos");
        var tag = $"T{Random.Shared.Next(1000, 9999)}";

        var lenovo = await CreateAndPublishAsync(
            seller,
            eletronicos,
            $"Notebook Ultrafino {tag}",
            240_000,
            new() { ["marca"] = $"Lenovo{tag}" },
            district: "Centro",
            lat: -22.32,
            lng: -49.07,
            colorSeed: 10);

        var farDell = await CreateAndPublishAsync(
            seller,
            eletronicos,
            $"Notebook Gamer {tag}",
            390_000,
            new() { ["marca"] = $"Dell{tag}" },
            district: "Zona Distante",
            lat: -22.55, // > 25 km de -22.32
            lng: -49.30,
            colorSeed: 80);

        await DrainListingsOutboxAsync();

        // Erro de digitação ("notebuk") encontra ambos via Typesense e ordena por menor preço
        var typo = (await api.CreateClient().GetFromJsonAsync<ListingSearchResponseDto>($"/api/v1/public/search/listings?q=notebuk%20{tag}&sort=price_asc"))!;
        typo.Hits.Select(h => h.Id).ShouldContain(lenovo.Id);
        typo.Hits.Select(h => h.Id).ShouldContain(farDell.Id);
        typo.Hits.First(h => h.Id == lenovo.Id || h.Id == farDell.Id).Id.ShouldBe(lenovo.Id);

        // Filtro por atributo dinâmico (marca:Lenovo{tag})
        var byAttr = (await api.CreateClient().GetFromJsonAsync<ListingSearchResponseDto>($"/api/v1/public/search/listings?attr=marca:Lenovo{tag}"))!;
        byAttr.Hits.Select(h => h.Id).ShouldContain(lenovo.Id);
        byAttr.Hits.Select(h => h.Id).ShouldNotContain(farDell.Id);

        // Filtro por raio de 5 km exclui anúncio distante
        var nearby = (await api.CreateClient().GetFromJsonAsync<ListingSearchResponseDto>($"/api/v1/public/search/listings?q={tag}&lat=-22.32&lng=-49.07&radiusKm=5&sort=nearest"))!;
        nearby.Hits.Select(h => h.Id).ShouldContain(lenovo.Id);
        nearby.Hits.Select(h => h.Id).ShouldNotContain(farDell.Id);

        // Pausar anúncio remove imediatamente do índice após processar outbox
        (await seller.PostAsync($"/api/v1/me/listings/{lenovo.Id}/pause", null)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await DrainListingsOutboxAsync();

        var afterPause = (await api.CreateClient().GetFromJsonAsync<ListingSearchResponseDto>($"/api/v1/public/search/listings?attr=marca:Lenovo{tag}"))!;
        afterPause.Hits.Select(h => h.Id).ShouldNotContain(lenovo.Id);

        // Reindexação completa devolve contagem de anúncios indexados
        var op = TestMarket.WithPermissions(api, SearchPermissions.Reindex);
        var reindex = await op.PostAsync("/api/v1/admin/search/reindex", null);
        reindex.StatusCode.ShouldBe(HttpStatusCode.OK);
        var summary = (await reindex.Content.ReadFromJsonAsync<ReindexResultDto>())!;
        summary.ListingsIndexed.ShouldBeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public async Task CA_CLS2_02_Favorito_recebe_notificacao_ao_reduzir_preco_RN_CLS_05()
    {
        await TestCities.ExampleCityOpen(api);
        var seller = await TestMarket.Consumer(api);
        var buyer = await TestMarket.Consumer(api);
        var moveis = await CategoryIdAsync(api, "Móveis");
        var pushToken = $"ExponentPushToken[fav-{Guid.NewGuid():N}]";
        await RegisterPushTokenAsync(buyer, pushToken);

        var listing = await CreateAndPublishAsync(seller, moveis, $"Cadeira Escritório {Guid.NewGuid():N}"[..36], 50_000, colorSeed: 40);
        await DrainListingsOutboxAsync();

        // Favoritar anúncio (idempotente)
        (await buyer.PutAsync($"/api/v1/me/listings/favorites/{listing.Id}", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await buyer.PutAsync($"/api/v1/me/listings/favorites/{listing.Id}", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var myFavs = (await buyer.GetFromJsonAsync<List<PublicListingCardDto>>("/api/v1/me/listings/favorites"))!;
        myFavs.ShouldContain(f => f.Id == listing.Id);

        // Anunciante baixa preço de R$ 500 para R$ 400
        var put = await seller.PutAsJsonAsync($"/api/v1/me/listings/{listing.Id}", new
        {
            categoryId = moveis,
            title = listing.Title,
            description = listing.Description,
            priceCents = 40_000L,
            condition = "like_new",
            acceptsTrade = true,
            attributes = new Dictionary<string, string>(),
            city = "Cidade Exemplo",
            state = "SP",
            district = "Centro",
            latitude = -22.32,
            longitude = -49.07,
        });
        put.StatusCode.ShouldBe(HttpStatusCode.OK, await put.Content.ReadAsStringAsync());

        var pushOutbox = api.Services.GetRequiredService<SimulatedPushOutbox>();
        var beforeCount = pushOutbox.Sent.Count(m => m.Tokens.Contains(pushToken));

        await DrainListingsOutboxAsync();

        var sent = pushOutbox.Sent
            .Where(m => m.Tokens.Contains(pushToken) && m.Data is not null && m.Data.TryGetValue("type", out var t) && t == NotificationTypes.ListingPriceDropped)
            .ToList();
        sent.Count.ShouldBe(1);
        sent[0].Data!["listingId"].ShouldBe(listing.Id.ToString());

        // Segundo dreno não duplica
        await DrainListingsOutboxAsync();
        var afterSecondDrain = pushOutbox.Sent.Count(m => m.Tokens.Contains(pushToken));
        afterSecondDrain.ShouldBe(beforeCount + 1);
    }

    [Fact]
    public async Task CA_CLS2_03_Alerta_de_busca_salva_dispara_push_para_novo_anuncio_compativel()
    {
        await TestCities.ExampleCityOpen(api);
        var buyer = await TestMarket.Consumer(api);
        var seller = await TestMarket.Consumer(api);
        var esportes = await CategoryIdAsync(api, "Esportes e lazer");
        var pushToken = $"ExponentPushToken[alert-{Guid.NewGuid():N}]";
        await RegisterPushTokenAsync(buyer, pushToken);

        var keyword = $"Veloz{Random.Shared.Next(1000, 9999)}";
        var createAlert = await buyer.PostAsJsonAsync("/api/v1/me/listings/alerts", new
        {
            name = $"Bikes {keyword}",
            queryText = keyword,
            categoryId = esportes,
            city = "Cidade Exemplo",
            state = "SP",
            minPriceCents = (long?)null,
            maxPriceCents = 120_000L,
            condition = (string?)null,
        });
        createAlert.StatusCode.ShouldBe(HttpStatusCode.Created, await createAlert.Content.ReadAsStringAsync());
        var alert = (await createAlert.Content.ReadFromJsonAsync<SavedSearchAlertDto>())!;

        // Anúncio acima do teto (R$ 1.800) não dispara
        await CreateAndPublishAsync(seller, esportes, $"Bicicleta {keyword} Cara", 180_000, colorSeed: 150);
        // Anúncio do próprio dono do alerta não dispara
        await CreateAndPublishAsync(buyer, esportes, $"Bicicleta {keyword} Minha", 90_000, colorSeed: 170);
        // Anúncio compatível de outro anunciante (R$ 950) dispara!
        var matching = await CreateAndPublishAsync(seller, esportes, $"Bicicleta {keyword} Aro 29", 95_000, colorSeed: 190);

        await DrainListingsOutboxAsync();

        var pushOutbox = api.Services.GetRequiredService<SimulatedPushOutbox>();
        var alertsSent = pushOutbox.Sent
            .Where(m => m.Tokens.Contains(pushToken) && m.Data is not null && m.Data.TryGetValue("type", out var t) && t == NotificationTypes.SavedSearchMatch)
            .ToList();
        alertsSent.Count.ShouldBe(1);
        alertsSent[0].Data!["alertId"].ShouldBe(alert.Id.ToString());
        alertsSent[0].Data!["listingId"].ShouldBe(matching.Id.ToString());
    }

    [Fact]
    public async Task CA_CLS2_04_Isolamento_de_favoritos_e_alertas_entre_contas()
    {
        var userA = await TestMarket.Consumer(api);
        var userB = await TestMarket.Consumer(api);

        var alertResp = await userA.PostAsJsonAsync("/api/v1/me/listings/alerts", new
        {
            name = "Alerta privado A",
            queryText = "mesa",
            categoryId = (Guid?)null,
            city = "Cidade Exemplo",
            state = "SP",
            minPriceCents = (long?)null,
            maxPriceCents = 50_000L,
            condition = (string?)null,
        });
        alertResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var alertA = (await alertResp.Content.ReadFromJsonAsync<SavedSearchAlertDto>())!;

        var alertsB = (await userB.GetFromJsonAsync<List<SavedSearchAlertDto>>("/api/v1/me/listings/alerts"))!;
        alertsB.ShouldNotContain(a => a.Id == alertA.Id);

        // Usuário B não consegue apagar alerta do usuário A
        var deleteByB = await userB.DeleteAsync($"/api/v1/me/listings/alerts/{alertA.Id}");
        deleteByB.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Usuário A apaga o próprio alerta normalmente
        var deleteByA = await userA.DeleteAsync($"/api/v1/me/listings/alerts/{alertA.Id}");
        deleteByA.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }
}
