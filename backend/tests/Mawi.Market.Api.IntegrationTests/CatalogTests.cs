using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Mawi.Market.Application.Events;
using Mawi.Market.Modules.Catalog.Application;
using Mawi.Market.Modules.Identity.Application;
using Mawi.Market.Modules.Identity.Infrastructure;
using Mawi.Market.Modules.Sellers.Application;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Modules.Sellers.Infrastructure;
using Mawi.Market.Modules.Taxonomy.Application;
using Mawi.Market.SharedKernel.Time;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Sellers;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>SPEC-CAT-001 — cardápio, complementos e disponibilidade.</summary>
[Collection(ApiCollection.Name)]
public sealed class CatalogTests(ApiFactory api)
{
    private sealed record Problem(string Code);

    private sealed record Store(Guid SellerId, string Slug, HttpClient Owner, string OwnerRefresh);

    private static async Task<string> CodeOf(HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<Problem>())!.Code;

    private static string NewPhone() => $"119{Random.Shared.Next(10_000_000, 99_999_999)}";

    private async Task<AuthTokens> Login(string phone)
    {
        var anonymous = api.CreateClient();
        await anonymous.PostAsJsonAsync("/api/v1/auth/otp", new { phone });
        var code = api.Services.GetRequiredService<SimulatedOtpOutbox>().LastCodeFor(phone)!;
        var login = await anonymous.PostAsJsonAsync("/api/v1/auth/otp/verify", new { phone, code, app = "partner", deviceId = "portal", deviceName = "Teste", platform = "web" });
        return (await login.Content.ReadFromJsonAsync<AuthTokens>())!;
    }

    private async Task<AuthTokens> Renew(string refreshToken) =>
        (await (await api.CreateClient().PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken, app = "partner" })).Content.ReadFromJsonAsync<AuthTokens>())!;

    private HttpClient As(string accessToken, Guid sellerId)
    {
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        client.DefaultRequestHeaders.Add(SellerScopeExtensions.Header, sellerId.ToString());
        return client;
    }

    private HttpClient Reviewer()
    {
        var client = api.CreateClient();
        var token = DevTokens.Issue(api.Services.GetRequiredService<IOptions<JwtOptions>>().Value, Guid.CreateVersion7(), [], permissions: [SellersPermissions.Review]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>Loja aprovada na Cidade Exemplo (aberta): aparece para o consumidor.</summary>
    private async Task<Store> NewApprovedStore()
    {
        await TestCities.ExampleCityOpen(api);
        var tokens = await Login(NewPhone());
        var me = api.CreateClient();
        me.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        var cnpj = SimulatedCnpjLookup.Make($"{Random.Shared.Next(30_000_000, 99_999_999)}0001");
        var seller = (await (await me.PostAsJsonAsync("/api/v1/me/sellers", new { cnpj })).Content.ReadFromJsonAsync<MySellerDto>())!;
        tokens = await Renew(tokens.RefreshToken);
        var owner = As(tokens.AccessToken, seller.Id);
        var address = new { zipCode = "17010100", street = "Rua das Flores", number = "1", district = "Centro", city = "Cidade Exemplo", state = "SP" };
        (await owner.PatchAsJsonAsync("/api/v1/seller/profile", new { publicPhone = "(14) 3333-4444", address })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await owner.PostAsync("/api/v1/seller/submit", null)).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        (await Reviewer().PostAsJsonAsync($"/api/v1/admin/sellers/{seller.Id}/approve", new { })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var slug = (await owner.GetFromJsonAsync<SellerProfileDto>("/api/v1/seller/profile"))!.Slug;
        return new Store(seller.Id, slug, owner, tokens.RefreshToken);
    }

    /// <summary>Atendente convidado e aceito (só pode esgotar/reativar).</summary>
    private async Task<HttpClient> Attendant(Store store)
    {
        var phone = NewPhone();
        (await store.Owner.PostAsJsonAsync("/api/v1/seller/invitations", new { phone, role = "attendant" })).StatusCode.ShouldBe(HttpStatusCode.Created);
        var tokens = await Login(phone);
        var me = api.CreateClient();
        me.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        var invitation = (await me.GetFromJsonAsync<List<MyInvitationDto>>("/api/v1/me/invitations"))!.Single(i => i.SellerId == store.SellerId);
        (await me.PostAsync($"/api/v1/me/invitations/{invitation.Id}/accept", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        return As((await Renew(tokens.RefreshToken)).AccessToken, store.SellerId);
    }

    private async Task<Guid> CategoryId(string name) =>
        (await api.CreateClient().GetFromJsonAsync<List<CategoryNodeDto>>("/api/v1/public/categories?vertical=delivery"))!
            .SelectMany(n => n.Children.Prepend(n)).First(n => n.Name == name).Id;

    private static async Task<Guid> Section(HttpClient owner, string name)
    {
        var menu = (await owner.GetFromJsonAsync<SellerMenuDto>("/api/v1/seller/catalog/menu"))!;
        var sections = menu.Sections.Select(s => new { id = (Guid?)s.Id, name = s.Name, itemIds = (Guid[]?)null }).ToList();
        sections.Add(new { id = (Guid?)null, name, itemIds = (Guid[]?)null });
        (await owner.PutAsJsonAsync("/api/v1/seller/catalog/menu", new { sections })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        return (await owner.GetFromJsonAsync<SellerMenuDto>("/api/v1/seller/catalog/menu"))!.Sections.Last(s => s.Name == name).Id;
    }

    private static async Task<HttpResponseMessage> CreateItem(HttpClient owner, Guid section, Guid category, string name, long price, object? attributes = null, string? from = null, string? to = null) =>
        await owner.PostAsJsonAsync("/api/v1/seller/catalog/items", new
        {
            sectionId = section, categoryId = category, name, description = "Teste", priceCents = price,
            sizes = Array.Empty<object>(), optionGroupIds = Array.Empty<Guid>(), attributes = attributes ?? new { }, availableFrom = from, availableTo = to, allowsHalfAndHalf = false,
        });

    private static async Task<Guid> PublishedItem(HttpClient owner, Guid section, Guid category, string name, long price, string? from = null, string? to = null)
    {
        var created = await CreateItem(owner, section, category, name, price, from: from, to: to);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = (await created.Content.ReadFromJsonAsync<ItemRefDto>())!.Id;
        (await owner.PostAsync($"/api/v1/seller/catalog/items/{id}/publish", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        return id;
    }

    private async Task<PublicItemDto> PublicItem(string slug, Guid id, HttpClient? client = null) =>
        (await (client ?? api.CreateClient()).GetFromJsonAsync<PublicMenuDto>($"/api/v1/public/sellers/{slug}/menu"))!.Sections.SelectMany(s => s.Items).Single(i => i.Id == id);

    [Fact]
    public async Task CA_CAT_02_Item_esgotado_aparece_como_esgotado_e_indisponivel()
    {
        var store = await NewApprovedStore();
        var pizzas = await Section(store.Owner, "Pizzas");
        var item = await PublishedItem(store.Owner, pizzas, await CategoryId("Pizza"), "Calabresa", 5990);

        (await PublicItem(store.Slug, item)).Available.ShouldBeTrue();
        (await store.Owner.PostAsync($"/api/v1/seller/catalog/items/{item}/sold-out", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var soldOut = await PublicItem(store.Slug, item);
        soldOut.SoldOut.ShouldBeTrue();
        soldOut.Available.ShouldBeFalse();
    }

    [Fact]
    public async Task CA_CAT_03_Item_com_horario_ate_11h_nao_esta_disponivel_as_11h01()
    {
        var store = await NewApprovedStore();
        var section = await Section(store.Owner, "Café da manhã");
        var item = await PublishedItem(store.Owner, section, await CategoryId("Doces"), "Pão na chapa", 900, "06:00", "11:00");

        // 11:00 e 11:01 em Brasília (UTC-3) = 14:00 e 14:01 UTC.
        async Task<bool> AvailableAt(int minute)
        {
            await using var host = api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IClock>(new FixedClock(new DateTimeOffset(2026, 12, 15, 14, minute, 0, TimeSpan.Zero)))));
            return (await PublicItem(store.Slug, item, host.CreateClient())).Available;
        }

        (await AvailableAt(0)).ShouldBeTrue();
        (await AvailableAt(1)).ShouldBeFalse();
    }

    [Fact]
    public async Task CA_CAT_04_Revenda_sem_licenca_ANP_nao_publica_gas()
    {
        var store = await NewApprovedStore();
        var section = await Section(store.Owner, "Gás");
        var created = await CreateItem(store.Owner, section, await CategoryId("Gás de cozinha"), "Gás P13 (troca)", 11000, new { botijao = "P13", troca = "true" });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = (await created.Content.ReadFromJsonAsync<ItemRefDto>())!.Id;

        var publish = await store.Owner.PostAsync($"/api/v1/seller/catalog/items/{id}/publish", null);

        publish.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeOf(publish)).ShouldBe("sellers.license_required");
    }

    [Fact]
    public async Task CA_CAT_05_Atendente_esgota_e_cardapio_publico_reflete_em_ate_5s()
    {
        var store = await NewApprovedStore();
        var section = await Section(store.Owner, "Lanches");
        var item = await PublishedItem(store.Owner, section, await CategoryId("Lanches"), "X-Salada", 2500);
        var attendant = await Attendant(store);

        var clock = Stopwatch.StartNew();
        (await attendant.PostAsync($"/api/v1/seller/catalog/items/{item}/sold-out", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var response = await api.CreateClient().GetAsync($"/api/v1/public/sellers/{store.Slug}/menu");
        var menu = (await response.Content.ReadFromJsonAsync<PublicMenuDto>())!;

        menu.Sections.SelectMany(s => s.Items).Single(i => i.Id == item).SoldOut.ShouldBeTrue();
        clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(5));
        response.Headers.CacheControl!.MaxAge.ShouldNotBeNull().ShouldBeLessThanOrEqualTo(TimeSpan.FromSeconds(5));

        // Atendente não edita o cardápio, só o status.
        (await attendant.PostAsync($"/api/v1/seller/catalog/items/{item}/deactivate", null)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CreateItem(attendant, section, await CategoryId("Lanches"), "X-Bacon", 2900)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task RN_CAT_01_Atributo_obrigatorio_da_categoria_impede_publicar()
    {
        var store = await NewApprovedStore();
        var section = await Section(store.Owner, "Água");
        var created = await CreateItem(store.Owner, section, await CategoryId("Água mineral"), "Água 20 L", 1500, new { volume = "20 L" });
        var id = (await created.Content.ReadFromJsonAsync<ItemRefDto>())!.Id;

        (await CodeOf(await store.Owner.PostAsync($"/api/v1/seller/catalog/items/{id}/publish", null))).ShouldBe("catalog.attributes_invalid");
    }

    [Fact]
    public async Task RN_CAT_07_Categoria_proibida_nao_aceita_item()
    {
        var op = TaxonomyTests.Operator(api);
        var forbidden = await TaxonomyTests.Create(op, "Proibida", rules: new { requiredLicenses = Array.Empty<string>(), prohibited = true });
        var store = await NewApprovedStore();
        var section = await Section(store.Owner, "Diversos");

        var response = await CreateItem(store.Owner, section, forbidden, "Fogos", 1000);

        (await CodeOf(response)).ShouldBe("catalog.category_prohibited");
    }

    [Fact]
    public async Task RN_CAT_05_Licenca_vencida_tira_itens_da_categoria_do_ar()
    {
        var op = TaxonomyTests.Operator(api);
        var category = await TaxonomyTests.Create(op, "Regulada");
        var store = await NewApprovedStore();
        var section = await Section(store.Owner, "Regulados");
        var item = await PublishedItem(store.Owner, section, category, "Produto regulado", 1000);

        // A categoria passa a exigir licença que a loja não tem: o item sai do ar (RN-TAX-04).
        (await op.PutAsJsonAsync($"/api/v1/admin/categories/{category}/rules", new { requiredLicenses = new[] { LicenseTypes.SanitaryLicense }, prohibited = false }))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await Deliver(new Mawi.Market.Modules.Taxonomy.Contracts.CategoryRulesChangedIntegrationEvent([category]));

        var mine = (await store.Owner.GetFromJsonAsync<List<ItemDto>>("/api/v1/seller/catalog/items"))!.Single(i => i.Id == item);
        mine.Status.ShouldBe("blocked");
        mine.BlockReason.ShouldBe("license_required");
        (await api.CreateClient().GetFromJsonAsync<PublicMenuDto>($"/api/v1/public/sellers/{store.Slug}/menu"))!.Sections.SelectMany(s => s.Items).ShouldNotContain(i => i.Id == item);

        // Regra volta atrás: o item volta ao ar.
        (await op.PutAsJsonAsync($"/api/v1/admin/categories/{category}/rules", new { requiredLicenses = Array.Empty<string>(), prohibited = false })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await Deliver(new Mawi.Market.Modules.Taxonomy.Contracts.CategoryRulesChangedIntegrationEvent([category]));
        (await PublicItem(store.Slug, item)).Available.ShouldBeTrue();

        // Licença vencida (evento do módulo sellers) com a categoria exigindo a licença.
        (await op.PutAsJsonAsync($"/api/v1/admin/categories/{category}/rules", new { requiredLicenses = new[] { LicenseTypes.SanitaryLicense }, prohibited = false })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await Deliver(new LicenseExpiredIntegrationEvent(store.SellerId, LicenseTypes.SanitaryLicense, []));
        (await store.Owner.GetFromJsonAsync<List<ItemDto>>("/api/v1/seller/catalog/items"))!.Single(i => i.Id == item).Status.ShouldBe("blocked");
    }

    [Fact]
    public async Task CA_TAX_04_Categoria_com_itens_e_ocultada_e_itens_continuam_acessiveis_a_loja()
    {
        var op = TaxonomyTests.Operator(api);
        var category = await TaxonomyTests.Create(op, "Com itens");
        var store = await NewApprovedStore();
        var section = await Section(store.Owner, "Seção");
        var item = await PublishedItem(store.Owner, section, category, "Item da categoria", 1000);

        var result = (await (await op.DeleteAsync($"/api/v1/admin/categories/{category}")).Content.ReadFromJsonAsync<DeleteCategoryResultDto>())!;

        result.ShouldBe(new DeleteCategoryResultDto(false, true));
        (await store.Owner.GetFromJsonAsync<List<ItemDto>>("/api/v1/seller/catalog/items"))!.ShouldContain(i => i.Id == item);
        (await PublicItem(store.Slug, item)).Available.ShouldBeTrue();
    }

    [Fact]
    public async Task Cardapio_de_loja_nao_aprovada_nao_e_publico()
    {
        (await api.CreateClient().GetAsync("/api/v1/public/sellers/loja-que-nao-existe/menu")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private async Task Deliver<TEvent>(TEvent integrationEvent)
        where TEvent : Mawi.Market.SharedKernel.Events.IIntegrationEvent
    {
        await using var scope = api.Services.CreateAsyncScope();
        foreach (var handler in scope.ServiceProvider.GetServices<IIntegrationEventHandler<TEvent>>())
        {
            await handler.Handle(integrationEvent, CancellationToken.None);
        }
    }
}
