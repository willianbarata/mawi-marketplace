using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Mawi.Market.Modules.Catalog.Application;
using Mawi.Market.Modules.Geo.Application;
using Mawi.Market.Modules.Identity.Application;
using Mawi.Market.Modules.Identity.Infrastructure;
using Mawi.Market.Modules.Sellers.Application;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Modules.Sellers.Infrastructure;
using Mawi.Market.Modules.Taxonomy.Application;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Sellers;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>Loja aprovada e aberta na Cidade Exemplo, com dono logado (cabeçalho da loja já posto).</summary>
internal sealed record TestStore(Guid SellerId, string Slug, HttpClient Owner);

/// <summary>Montagem comum de loja, cardápio, área de entrega, equipe e consumidor (SPEC-SEL-002, ORD, PAY, DLV).</summary>
internal static class TestMarket
{
    public const double StoreLat = -22.3210, StoreLng = -49.0720; // Rua das Flores, 1
    public const double IpesLat = -22.3050, IpesLng = -49.0600;   // ~2,2 km
    public const double FarLat = -22.2700, FarLng = -49.0200;     // fora dos 3 km

    private sealed record Problem(string Code);

    public static async Task<string> CodeOf(HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<Problem>())!.Code;

    public static string NewPhone() => $"119{Random.Shared.Next(10_000_000, 99_999_999)}";

    public static async Task<AuthTokens> Login(ApiFactory api, string phone, string app = "partner")
    {
        var anonymous = api.CreateClient();
        await anonymous.PostAsJsonAsync("/api/v1/auth/otp", new { phone });
        var code = api.Services.GetRequiredService<SimulatedOtpOutbox>().LastCodeFor(phone)!;
        var login = await anonymous.PostAsJsonAsync("/api/v1/auth/otp/verify", new { phone, code, app, deviceId = $"{app}-test", deviceName = "Teste", platform = "web" });
        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await login.Content.ReadFromJsonAsync<AuthTokens>())!;
    }

    public static async Task<AuthTokens> Renew(ApiFactory api, string refreshToken, string app = "partner") =>
        (await (await api.CreateClient().PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken, app })).Content.ReadFromJsonAsync<AuthTokens>())!;

    public static HttpClient As(ApiFactory api, string accessToken, Guid? sellerId = null)
    {
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (sellerId is { } id)
        {
            client.DefaultRequestHeaders.Add(SellerScopeExtensions.Header, id.ToString());
        }

        return client;
    }

    public static HttpClient WithPermissions(ApiFactory api, params string[] permissions)
    {
        var client = api.CreateClient();
        var token = DevTokens.Issue(api.Services.GetRequiredService<IOptions<JwtOptions>>().Value, Guid.CreateVersion7(), [], permissions: permissions);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>Consumidor logado pelo app MAWI (conta de verdade, com telefone).</summary>
    public static async Task<HttpClient> Consumer(ApiFactory api)
    {
        var tokens = await Login(api, NewPhone(), "consumer");
        return As(api, tokens.AccessToken);
    }

    public static async Task<TestStore> ApprovedStore(ApiFactory api, bool withDeliveryArea = true)
    {
        await TestCities.ExampleCityOpen(api);
        var tokens = await Login(api, NewPhone());
        var me = As(api, tokens.AccessToken);
        var cnpj = SimulatedCnpjLookup.Make($"{Random.Shared.Next(30_000_000, 99_999_999)}0001");
        var seller = (await (await me.PostAsJsonAsync("/api/v1/me/sellers", new { cnpj })).Content.ReadFromJsonAsync<MySellerDto>())!;
        tokens = await Renew(api, tokens.RefreshToken);
        var owner = As(api, tokens.AccessToken, seller.Id);
        var address = new { zipCode = "17010100", street = "Rua das Flores", number = "1", district = "Centro", city = "Cidade Exemplo", state = "SP" };
        (await owner.PatchAsJsonAsync("/api/v1/seller/profile", new { publicPhone = "(14) 3333-4444", address })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await owner.PostAsync("/api/v1/seller/submit", null)).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        (await WithPermissions(api, SellersPermissions.Review).PostAsJsonAsync($"/api/v1/admin/sellers/{seller.Id}/approve", new { })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        if (withDeliveryArea)
        {
            var zones = new
            {
                originLatitude = StoreLat, originLongitude = StoreLng,
                bands = new object[] { new { kind = "radius", radiusKm = 3.0, feeCents = 600L, etaMinutes = 40 } },
            };
            (await owner.PutAsJsonAsync("/api/v1/seller/delivery-zones", zones)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        var slug = (await owner.GetFromJsonAsync<SellerProfileDto>("/api/v1/seller/profile"))!.Slug;
        return new TestStore(seller.Id, slug, owner);
    }

    /// <summary>Membro convidado e aceito com o papel; o cliente já vem no escopo da loja.</summary>
    public static async Task<(HttpClient Client, Guid AccountId)> Member(ApiFactory api, TestStore store, string role, string app = "partner")
    {
        var phone = NewPhone();
        (await store.Owner.PostAsJsonAsync("/api/v1/seller/invitations", new { phone, role })).StatusCode.ShouldBe(HttpStatusCode.Created);
        var tokens = await Login(api, phone, app);
        var me = As(api, tokens.AccessToken);
        var invitation = (await me.GetFromJsonAsync<List<MyInvitationDto>>("/api/v1/me/invitations"))!.Single(i => i.SellerId == store.SellerId);
        (await me.PostAsync($"/api/v1/me/invitations/{invitation.Id}/accept", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var renewed = await Renew(api, tokens.RefreshToken, app);
        var profile = await me.GetFromJsonAsync<MeDto>("/api/v1/me");
        return (As(api, renewed.AccessToken, store.SellerId), profile!.Id);
    }

    public static async Task<Guid> CategoryId(ApiFactory api, string name) =>
        (await api.CreateClient().GetFromJsonAsync<List<CategoryNodeDto>>("/api/v1/public/categories?vertical=delivery"))!
            .SelectMany(n => n.Children.Prepend(n)).First(n => n.Name == name).Id;

    public static async Task<Guid> Section(HttpClient owner, string name)
    {
        var menu = (await owner.GetFromJsonAsync<SellerMenuDto>("/api/v1/seller/catalog/menu"))!;
        var sections = menu.Sections.Select(s => new { id = (Guid?)s.Id, name = s.Name, itemIds = (Guid[]?)null }).ToList();
        sections.Add(new { id = (Guid?)null, name, itemIds = (Guid[]?)null });
        (await owner.PutAsJsonAsync("/api/v1/seller/catalog/menu", new { sections })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        return (await owner.GetFromJsonAsync<SellerMenuDto>("/api/v1/seller/catalog/menu"))!.Sections.Last(s => s.Name == name).Id;
    }

    public static async Task<Guid> Item(HttpClient owner, Guid section, Guid category, string name, long price, object? attributes = null, object[]? sizes = null, Guid[]? groups = null, bool halfAndHalf = false)
    {
        var created = await owner.PostAsJsonAsync("/api/v1/seller/catalog/items", new
        {
            sectionId = section, categoryId = category, name, description = "Teste", priceCents = price,
            sizes = sizes ?? [], optionGroupIds = groups ?? [], attributes = attributes ?? new { }, availableFrom = (string?)null, availableTo = (string?)null, allowsHalfAndHalf = halfAndHalf,
        });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = (await created.Content.ReadFromJsonAsync<ItemRefDto>())!.Id;
        (await owner.PostAsync($"/api/v1/seller/catalog/items/{id}/publish", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        return id;
    }

    public static async Task<Guid> Address(HttpClient consumer, double lat = IpesLat, double lng = IpesLng)
    {
        var response = await consumer.PostAsJsonAsync("/api/v1/me/addresses", new
        {
            label = "Casa", zipCode = "17020100", street = "Rua dos Ipês", number = "1", district = "Jardim América", city = "Cidade Exemplo", state = "SP",
            latitude = lat, longitude = lng, confirmFarPin = true,
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<SavedAddressDto>())!.Id;
    }
}
