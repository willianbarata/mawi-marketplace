using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Mawi.Market.Api;
using Mawi.Market.Modules.Geo.Application;
using Mawi.Market.Modules.Geo.Contracts;
using Mawi.Market.Modules.Geo.Infrastructure;
using Mawi.Market.Web.Auth;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>Cidades dos testes (mesmo banco para a suíte inteira: criar é idempotente).</summary>
internal static class TestCities
{
    public static HttpClient CityManager(ApiFactory api)
    {
        var client = api.CreateClient();
        var token = DevTokens.Issue(api.Services.GetRequiredService<IOptions<JwtOptions>>().Value, Guid.CreateVersion7(), [], permissions: [GeoPermissions.Manage]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>A "Cidade Exemplo" dos mapas simulados, aberta.</summary>
    public static Task<Guid> ExampleCityOpen(ApiFactory api) =>
        Ensure(api, SimulatedMaps.CityName, SimulatedMaps.State, SimulatedMaps.IbgeCode, SimulatedMaps.CenterLatitude, SimulatedMaps.CenterLongitude, radiusKm: 15, open: true);

    public static async Task<Guid> Ensure(ApiFactory api, string name, string state, string ibge, double lat, double lng, double radiusKm, bool open)
    {
        var manager = CityManager(api);
        var created = await manager.PostAsJsonAsync("/api/v1/admin/cities", new { name, state, ibgeCode = ibge, latitude = lat, longitude = lng, radiusKm });
        created.StatusCode.ShouldBeOneOf(HttpStatusCode.Created, HttpStatusCode.Conflict);
        var city = (await manager.GetFromJsonAsync<List<AdminCityDto>>("/api/v1/admin/cities"))!.Single(c => c.IbgeCode == ibge);
        if (open && city.Status != CityStatuses.Open)
        {
            (await manager.PostAsync($"/api/v1/admin/cities/{city.Id}/open", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        return city.Id;
    }
}
