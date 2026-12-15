using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Modules.Geo.Application;
using Mawi.Market.Modules.Geo.Domain;
using Mawi.Market.Modules.Geo.Infrastructure.Persistence;
using Mawi.Market.Modules.Identity.Application;
using Mawi.Market.Modules.Identity.Infrastructure;
using Mawi.Market.Modules.Sellers.Application;
using Mawi.Market.Modules.Sellers.Infrastructure;
using Mawi.Market.Web.Sellers;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>SPEC-GEO-001 — cidades atendidas, endereços e áreas de entrega.</summary>
[Collection(ApiCollection.Name)]
public sealed class GeoTests(ApiFactory api)
{
    // Ruas dos mapas simulados (SimulatedMaps): ponto do número 1.
    private const double OriginLat = -22.3210, OriginLng = -49.0720; // Rua das Flores (loja)

    private sealed record Problem(string Code);

    private static async Task<string> CodeOf(HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<Problem>())!.Code;

    private HttpClient Consumer() => api.ClientFor(Guid.CreateVersion7());

    /// <summary>Loja de verdade (membro dono) na Cidade Exemplo, com o cliente já no escopo da loja.</summary>
    private async Task<(Guid SellerId, HttpClient Client)> NewStore()
    {
        var phone = $"119{Random.Shared.Next(10_000_000, 99_999_999)}";
        var anonymous = api.CreateClient();
        await anonymous.PostAsJsonAsync("/api/v1/auth/otp", new { phone });
        var code = api.Services.GetRequiredService<SimulatedOtpOutbox>().LastCodeFor(phone)!;
        var login = await anonymous.PostAsJsonAsync("/api/v1/auth/otp/verify", new { phone, code, app = "partner", deviceId = "portal", deviceName = "Teste", platform = "web" });
        var tokens = (await login.Content.ReadFromJsonAsync<AuthTokens>())!;

        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        var cnpj = SimulatedCnpjLookup.Make($"{Random.Shared.Next(30_000_000, 99_999_999)}0001");
        var seller = (await (await client.PostAsJsonAsync("/api/v1/me/sellers", new { cnpj })).Content.ReadFromJsonAsync<MySellerDto>())!;

        var renewed = (await (await anonymous.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = tokens.RefreshToken, app = "partner" })).Content.ReadFromJsonAsync<AuthTokens>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", renewed.AccessToken);
        client.DefaultRequestHeaders.Add(SellerScopeExtensions.Header, seller.Id.ToString());
        var address = new { zipCode = "17010100", street = "Rua das Flores", number = "1", district = "Centro", city = "Cidade Exemplo", state = "SP" };
        (await client.PatchAsJsonAsync("/api/v1/seller/profile", new { publicPhone = "(14) 3333-4444", address })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        return (seller.Id, client);
    }

    private static object Radius(double km, long fee, int eta) => new { kind = "radius", radiusKm = km, feeCents = fee, etaMinutes = eta };

    private static object Zones(params object[] bands) => new { originLatitude = OriginLat, originLongitude = OriginLng, bands };

    /// <summary>Salva um endereço com o pino no ponto que o geocodificador simulado dá para a rua.</summary>
    private static async Task<SavedAddressDto> SaveAt(HttpClient consumer, string street, string district, string zip, double lat, double lng)
    {
        var response = await consumer.PostAsJsonAsync("/api/v1/me/addresses", new
        {
            label = "Casa", zipCode = zip, street, number = "1", district, city = "Cidade Exemplo", state = "SP", latitude = lat, longitude = lng,
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<SavedAddressDto>())!;
    }

    private static Task<SavedAddressDto> SaveIpes(HttpClient c) => SaveAt(c, "Rua dos Ipês", "Jardim América", "17020100", -22.3050, -49.0600); // ~2,2 km

    private static Task<SavedAddressDto> SaveBrasil(HttpClient c) => SaveAt(c, "Avenida Brasil", "Centro", "17010200", -22.3180, -49.0690); // ~0,5 km

    private static Task<SavedAddressDto> SavePalmeiras(HttpClient c) => SaveAt(c, "Avenida das Palmeiras", "Jardim Europa", "17040100", -22.3300, -49.0450); // ~3 km

    [Fact]
    public async Task CA_GEO_02_Endereco_na_faixa_externa_paga_a_taxa_dela()
    {
        await TestCities.ExampleCityOpen(api);
        var (sellerId, store) = await NewStore();
        (await store.PutAsJsonAsync("/api/v1/seller/delivery-zones", Zones(Radius(1.5, 300, 25), Radius(2.5, 600, 40)))).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var consumer = Consumer();
        var ipes = await SaveIpes(consumer);
        var quote = await consumer.GetFromJsonAsync<DeliveryQuoteDto>($"/api/v1/me/addresses/{ipes.Id}/quote?sellerId={sellerId}");
        quote!.Delivers.ShouldBeTrue();
        quote.FeeCents.ShouldBe(600);
        quote.EtaMinutes.ShouldBe(40);
        quote.DistanceMeters.ShouldBeInRange(2000, 2400);
    }

    [Fact]
    public async Task RN_GEO_05_Vale_a_faixa_mais_barata_que_contem_o_endereco()
    {
        await TestCities.ExampleCityOpen(api);
        var (sellerId, store) = await NewStore();
        await store.PutAsJsonAsync("/api/v1/seller/delivery-zones", Zones(Radius(2.5, 600, 40), Radius(1.5, 300, 25)));
        var consumer = Consumer();
        var near = await SaveBrasil(consumer);
        var quote = await consumer.GetFromJsonAsync<DeliveryQuoteDto>($"/api/v1/me/addresses/{near.Id}/quote?sellerId={sellerId}");
        quote!.FeeCents.ShouldBe(300);

        var zones = await store.GetFromJsonAsync<DeliveryAreaDto>("/api/v1/seller/delivery-zones");
        zones!.Bands.Count.ShouldBe(2);
        zones.City!.Name.ShouldBe("Cidade Exemplo");
    }

    [Fact]
    public async Task CA_GEO_01_Endereco_fora_de_todas_as_faixas_nao_entrega()
    {
        await TestCities.ExampleCityOpen(api);
        var (sellerId, store) = await NewStore();
        await store.PutAsJsonAsync("/api/v1/seller/delivery-zones", Zones(Radius(1.5, 300, 25), Radius(2.5, 600, 40)));
        var consumer = Consumer();
        var far = await SavePalmeiras(consumer);
        var quote = await consumer.GetFromJsonAsync<DeliveryQuoteDto>($"/api/v1/me/addresses/{far.Id}/quote?sellerId={sellerId}");
        quote!.Delivers.ShouldBeFalse();
        quote.FeeCents.ShouldBeNull();
        quote.DistanceMeters.ShouldBeGreaterThan(2500);

        // Loja sem área nenhuma também não entrega.
        var (otherId, _) = await NewStore();
        (await consumer.GetFromJsonAsync<DeliveryQuoteDto>($"/api/v1/me/addresses/{far.Id}/quote?sellerId={otherId}"))!.Delivers.ShouldBeFalse();
    }

    [Fact]
    public async Task CA_GEO_03_Cidade_nao_atendida_e_lista_de_espera()
    {
        var anonymous = api.CreateClient();
        var nowhere = await anonymous.GetFromJsonAsync<ResolvedCityDto>("/api/v1/public/cities/resolve?lat=-3.1&lng=-60.0");
        nowhere!.Served.ShouldBeFalse();
        nowhere.City.ShouldBeNull();

        await TestCities.Ensure(api, "Cidade Futura", "SP", "3599998", -21.00, -48.00, radiusKm: 10, open: false);
        var soon = await anonymous.GetFromJsonAsync<ResolvedCityDto>("/api/v1/public/cities/resolve?lat=-21.01&lng=-48.01");
        soon!.Served.ShouldBeFalse();
        soon.City!.Status.ShouldBe("pre_launch");

        await TestCities.ExampleCityOpen(api);
        var open = await anonymous.GetFromJsonAsync<ResolvedCityDto>("/api/v1/public/cities/resolve?lat=-22.32&lng=-49.07");
        open!.Served.ShouldBeTrue();
        (await anonymous.GetFromJsonAsync<List<CityDto>>("/api/v1/public/cities"))!.ShouldContain(c => c.Name == "Cidade Exemplo");

        // RN-GEO-06: sem consentimento não entra; com consentimento entra uma vez só e sai pelo token.
        var noConsent = await anonymous.PostAsJsonAsync("/api/v1/public/waitlist", new { cityName = "Manaus", state = "AM", contact = "pessoa@exemplo.com", consent = false });
        (await CodeOf(noConsent)).ShouldBe("geo.consent_required");
        (await CodeOf(await anonymous.PostAsJsonAsync("/api/v1/public/waitlist", new { cityName = "Manaus", state = "AM", contact = "123", consent = true }))).ShouldBe("geo.contact_invalid");

        var contact = $"p{Guid.NewGuid():N}@exemplo.com";
        var first = await anonymous.PostAsJsonAsync("/api/v1/public/waitlist", new { cityName = "Manaus", state = "AM", contact, consent = true });
        first.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var token = (await first.Content.ReadFromJsonAsync<WaitlistJoinedDto>())!.OptOutToken;
        var again = await anonymous.PostAsJsonAsync("/api/v1/public/waitlist", new { cityName = "Manaus", state = "AM", contact = contact.ToUpperInvariant(), consent = true });
        (await again.Content.ReadFromJsonAsync<WaitlistJoinedDto>())!.OptOutToken.ShouldBe(token);

        (await anonymous.DeleteAsync($"/api/v1/public/waitlist/{token}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await anonymous.DeleteAsync("/api/v1/public/waitlist/nao-existe")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using var scope = api.Services.CreateScope();
        var entry = await scope.ServiceProvider.GetRequiredService<GeoDbContext>().Waitlist.SingleAsync(w => w.OptOutToken == token);
        entry.OptedOutAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task CA_GEO_04_Quem_entrega_aqui_usa_indice_espacial_com_10_mil_faixas()
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GeoDbContext>();
        // Grade 100 x 100 de quadrados de ~1 km, longe das cidades dos outros testes.
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO geo.delivery_areas (id, seller_id, origin, created_at)
            SELECT md5('perf' || g)::uuid, md5('perf-seller' || g)::uuid, NULL, now() FROM generate_series(0, 9999) g;
            INSERT INTO geo.delivery_bands (id, area_id, seller_id, position, kind, radius_meters, neighborhood_ids, area, fee_cents, eta_minutes)
            SELECT md5('perf-band' || g)::uuid, md5('perf' || g)::uuid, md5('perf-seller' || g)::uuid, 0, 'Polygon', NULL, ARRAY[]::uuid[],
                   ST_Multi(ST_MakeEnvelope(-40 + (g % 100) * 0.02, -10 + (g / 100) * 0.02, -40 + (g % 100) * 0.02 + 0.01, -10 + (g / 100) * 0.02 + 0.01, 4326)), 500, 30
            FROM generate_series(0, 9999) g;
            ANALYZE geo.delivery_bands;
            """);
        try
        {
            var connection = db.Database.GetDbConnection();
            await connection.OpenAsync();
            await using var explain = connection.CreateCommand();
            explain.CommandText = "EXPLAIN SELECT DISTINCT seller_id FROM geo.delivery_bands WHERE ST_Contains(area, ST_SetSRID(ST_MakePoint(-39.015, -9.015), 4326))";
            var plan = new List<string>();
            await using (var reader = await explain.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                {
                    plan.Add(reader.GetString(0));
                }
            }

            string.Join('\n', plan).ShouldContain("ix_delivery_bands_area");

            var store = scope.ServiceProvider.GetRequiredService<IGeoStore>();
            var point = Spatial.Point(-9.015, -39.015);
            await store.SellersDeliveringToAsync(point, CancellationToken.None); // aquece
            var watch = Stopwatch.StartNew();
            var sellers = await store.SellersDeliveringToAsync(point, CancellationToken.None);
            watch.Stop();
            sellers.Count.ShouldBe(1);
            watch.ElapsedMilliseconds.ShouldBeLessThan(50);
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DELETE FROM geo.delivery_areas WHERE seller_id IN (SELECT md5('perf-seller' || g)::uuid FROM generate_series(0, 9999) g)");
        }
    }

    [Fact]
    public async Task CA_GEO_05_Endereco_de_outra_conta_nao_e_visivel()
    {
        await TestCities.ExampleCityOpen(api);
        var (sellerId, _) = await NewStore();
        var mine = Consumer();
        var address = await SaveBrasil(mine);
        var other = Consumer();

        (await other.GetFromJsonAsync<List<SavedAddressDto>>("/api/v1/me/addresses"))!.ShouldBeEmpty();
        (await other.GetAsync($"/api/v1/me/addresses/{address.Id}/quote?sellerId={sellerId}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.DeleteAsync($"/api/v1/me/addresses/{address.Id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await api.CreateClient().GetAsync("/api/v1/me/addresses")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        (await mine.GetFromJsonAsync<List<SavedAddressDto>>("/api/v1/me/addresses"))!.ShouldHaveSingleItem().CityId.ShouldNotBeNull();
        (await mine.DeleteAsync($"/api/v1/me/addresses/{address.Id}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await mine.GetFromJsonAsync<List<SavedAddressDto>>("/api/v1/me/addresses"))!.ShouldBeEmpty();
    }

    [Fact]
    public async Task RN_GEO_04_Pino_longe_do_endereco_pede_confirmacao()
    {
        var consumer = Consumer();
        object Body(double? lat, bool confirm) => new
        {
            zipCode = "17010100", street = "Rua das Flores", number = "10", district = "Centro", city = "Cidade Exemplo", state = "SP",
            latitude = lat, longitude = lat is null ? (double?)null : -49.0720, confirmFarPin = confirm,
        };

        (await CodeOf(await consumer.PostAsJsonAsync("/api/v1/me/addresses", Body(null, false)))).ShouldBe("geo.pin_required");
        var far = await consumer.PostAsJsonAsync("/api/v1/me/addresses", Body(-22.3260, false)); // ~550 m ao sul
        (await CodeOf(far)).ShouldBe("geo.pin_far");
        (await consumer.PostAsJsonAsync("/api/v1/me/addresses", Body(-22.3260, true))).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await consumer.PostAsJsonAsync("/api/v1/me/addresses", Body(-22.3212, false))).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task RN_GEO_05_Regras_das_faixas()
    {
        await TestCities.ExampleCityOpen(api);
        var (sellerId, store) = await NewStore();
        var six = Enumerable.Range(1, 6).Select(i => Radius(i, 100 * i, 30)).ToArray();
        (await CodeOf(await store.PutAsJsonAsync("/api/v1/seller/delivery-zones", Zones(six)))).ShouldBe("geo.bands_limit");
        (await CodeOf(await store.PutAsJsonAsync("/api/v1/seller/delivery-zones", new { bands = new[] { Radius(2, 500, 30) } }))).ShouldBe("geo.origin_required");
        (await CodeOf(await store.PutAsJsonAsync("/api/v1/seller/delivery-zones", Zones(Radius(2, -1, 30))))).ShouldBe("geo.fee_invalid");
        var crossed = new { kind = "polygon", polygon = new[] { new { latitude = -22.33, longitude = -49.08 }, new { latitude = -22.31, longitude = -49.06 }, new { latitude = -22.33, longitude = -49.06 }, new { latitude = -22.31, longitude = -49.08 } }, feeCents = 500, etaMinutes = 30 };
        (await CodeOf(await store.PutAsJsonAsync("/api/v1/seller/delivery-zones", Zones(crossed)))).ShouldBe("geo.polygon_invalid");
        (await CodeOf(await store.PutAsJsonAsync("/api/v1/seller/delivery-zones", Zones(new { kind = "neighborhoods", neighborhoodIds = new[] { Guid.NewGuid() }, feeCents = 500, etaMinutes = 30 }))))
            .ShouldBe("geo.band_neighborhoods_invalid");

        // Conta sem vínculo de dono/gerente com a loja não edita a área.
        var stranger = api.ClientFor(Guid.CreateVersion7(), sellerId);
        (await stranger.PutAsJsonAsync("/api/v1/seller/delivery-zones", Zones(Radius(2, 500, 30)))).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task RN_GEO_05_Faixa_por_bairros_usa_os_bairros_importados()
    {
        var cityId = await TestCities.ExampleCityOpen(api);
        var manager = TestCities.CityManager(api);
        // Vila Nova: quadrado em volta da Rua Sete de Setembro; Centro: em volta da Rua das Flores.
        const string geoJson = """
            {"type":"FeatureCollection","features":[
              {"type":"Feature","properties":{"name":"Vila Nova"},"geometry":{"type":"Polygon","coordinates":[[[-49.095,-22.350],[-49.075,-22.350],[-49.075,-22.330],[-49.095,-22.330],[-49.095,-22.350]]]}},
              {"type":"Feature","properties":{"name":"Centro"},"geometry":{"type":"Polygon","coordinates":[[[-49.080,-22.330],[-49.060,-22.330],[-49.060,-22.312],[-49.080,-22.312],[-49.080,-22.330]]]}}
            ]}
            """;
        (await CodeOf(await manager.PutAsJsonAsync($"/api/v1/admin/cities/{cityId}/neighborhoods", new { geoJson = "{\"features\":[]}" }))).ShouldBe("geo.neighborhoods_invalid");
        (await manager.PutAsJsonAsync($"/api/v1/admin/cities/{cityId}/neighborhoods", new { geoJson })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var (sellerId, store) = await NewStore();
        var zones = await store.GetFromJsonAsync<DeliveryAreaDto>("/api/v1/seller/delivery-zones");
        var vilaNova = zones!.Neighborhoods.Single(n => n.Name == "Vila Nova").Id;
        var band = new { kind = "neighborhoods", neighborhoodIds = new[] { vilaNova }, feeCents = 450, etaMinutes = 35 };
        (await store.PutAsJsonAsync("/api/v1/seller/delivery-zones", new { bands = new[] { band } })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var consumer = Consumer();
        var inVilaNova = await SaveAt(consumer, "Rua Sete de Setembro", "Vila Nova", "17030100", -22.3400, -49.0850);
        var inCentro = await SaveBrasil(consumer);
        (await consumer.GetFromJsonAsync<DeliveryQuoteDto>($"/api/v1/me/addresses/{inVilaNova.Id}/quote?sellerId={sellerId}"))!.FeeCents.ShouldBe(450);
        (await consumer.GetFromJsonAsync<DeliveryQuoteDto>($"/api/v1/me/addresses/{inCentro.Id}/quote?sellerId={sellerId}"))!.Delivers.ShouldBeFalse();
    }

    [Fact]
    public async Task RN_GEO_03_Ciclo_da_cidade_e_permissao()
    {
        var cityId = await TestCities.Ensure(api, "Cidade Ciclo", "SP", "3599997", -20.50, -47.50, radiusKm: 8, open: false);
        var manager = TestCities.CityManager(api);
        (await CodeOf(await manager.PostAsync($"/api/v1/admin/cities/{cityId}/pause", null))).ShouldBe("geo.city_transition_invalid");
        (await manager.PostAsync($"/api/v1/admin/cities/{cityId}/open", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await manager.PostAsync($"/api/v1/admin/cities/{cityId}/pause", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await api.CreateClient().GetFromJsonAsync<ResolvedCityDto>("/api/v1/public/cities/resolve?lat=-20.5&lng=-47.5"))!.Served.ShouldBeFalse();
        (await manager.PostAsync($"/api/v1/admin/cities/{cityId}/open", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var bad = await manager.PostAsJsonAsync("/api/v1/admin/cities", new { name = "X", state = "SP", ibgeCode = "1", latitude = 0, longitude = 0, radiusKm = 5 });
        (await CodeOf(bad)).ShouldBe("geo.city_invalid");
        (await Consumer().GetAsync("/api/v1/admin/cities")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
