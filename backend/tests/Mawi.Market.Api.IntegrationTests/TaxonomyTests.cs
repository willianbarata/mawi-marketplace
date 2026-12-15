using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Mawi.Market.Modules.Taxonomy.Application;
using Mawi.Market.Modules.Taxonomy.Contracts;
using Mawi.Market.Web.Auth;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>SPEC-TAX-001 — árvore de categorias e regras.</summary>
[Collection(ApiCollection.Name)]
public sealed class TaxonomyTests(ApiFactory api)
{
    private sealed record Problem(string Code);

    internal static HttpClient Operator(ApiFactory api, Guid? id = null)
    {
        var client = api.CreateClient();
        var token = DevTokens.Issue(api.Services.GetRequiredService<IOptions<JwtOptions>>().Value, id ?? Guid.CreateVersion7(), [], permissions: [TaxonomyPermissions.Manage]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    internal static async Task<Guid> Create(HttpClient op, string name, Guid? parentId = null, object? rules = null)
    {
        var response = await op.PostAsJsonAsync("/api/v1/admin/categories", new { vertical = "delivery", parentId, name = $"{name} {Guid.NewGuid().ToString("N")[..10]}", rules });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<AdminCategoryRefDto>())!.Id;
    }

    private async Task<AdminCategoryDto> Get(HttpClient op, Guid id) =>
        (await op.GetFromJsonAsync<List<AdminCategoryDto>>("/api/v1/admin/categories?vertical=delivery"))!.Single(c => c.Id == id);

    [Fact]
    public async Task Arvore_inicial_da_entrega_e_publica()
    {
        var tree = (await api.CreateClient().GetFromJsonAsync<List<CategoryNodeDto>>("/api/v1/public/categories?vertical=delivery"))!;

        tree.Select(n => n.Name).ShouldContain("Restaurantes");
        tree.Single(n => n.Name == "Água e gás").Children.Select(c => c.Name).ShouldBe(["Água mineral", "Gás de cozinha"], ignoreOrder: true);
        tree.ShouldNotContain(n => n.Name == "Bebidas"); // criada oculta (F7)
    }

    [Fact]
    public async Task CA_TAX_01_Subcategoria_herda_licenca_pela_api()
    {
        var op = Operator(api);
        var gas = await Create(op, "Gás", rules: new { requiredLicenses = new[] { "anp_glp_reseller" }, prohibited = false });
        var p13 = await Create(op, "Botijão P13", gas);

        var dto = await Get(op, p13);
        dto.Rules.RequiredLicenses.ShouldBe(["anp_glp_reseller"]);
        dto.InheritedRules.RequiredLicenses.ShouldBe(["anp_glp_reseller"]);
    }

    [Fact]
    public async Task CA_TAX_02_Afrouxar_regra_herdada_e_recusado_pela_api()
    {
        var op = Operator(api);
        var drinks = await Create(op, "Bebidas teste", rules: new { requiredLicenses = Array.Empty<string>(), minimumAge = 18, prohibited = false });
        var beer = await Create(op, "Cerveja", drinks);

        var response = await op.PutAsJsonAsync($"/api/v1/admin/categories/{beer}/rules", new { requiredLicenses = Array.Empty<string>(), minimumAge = (int?)null, prohibited = false });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<Problem>())!.Code.ShouldBe("taxonomy.rule_cannot_relax");
    }

    [Fact]
    public async Task CA_TAX_03_Historico_mostra_operador_data_e_valores_anteriores()
    {
        var operatorId = Guid.CreateVersion7();
        var op = Operator(api, operatorId);
        var water = await Create(op, "Água");
        var before = DateTimeOffset.UtcNow.AddMinutes(-1);

        (await op.PutAsJsonAsync($"/api/v1/admin/categories/{water}/rules", new { requiredLicenses = new[] { "sanitary_license" }, minimumAge = (int?)null, prohibited = false }))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var history = (await op.GetFromJsonAsync<List<CategoryChangeDto>>($"/api/v1/admin/categories/{water}/history"))!;
        var change = history.First(h => h.Kind == "rules");
        change.ChangedBy.ShouldBe(operatorId);
        change.ChangedAt.ShouldBeGreaterThan(before);
        var previous = System.Text.Json.JsonDocument.Parse(change.Before.ShouldNotBeNull()).RootElement;
        previous.GetProperty("requiredLicenses").GetArrayLength().ShouldBe(0);
        change.After.ShouldNotBeNull().ShouldContain("sanitary_license");
    }

    [Fact]
    public async Task RN_TAX_04_Mudanca_na_mae_propaga_para_a_subarvore()
    {
        var op = Operator(api);
        var parent = await Create(op, "Mãe");
        var child = await Create(op, "Filha", parent);
        var grandchild = await Create(op, "Neta", child);

        (await op.PutAsJsonAsync($"/api/v1/admin/categories/{parent}/rules", new { requiredLicenses = Array.Empty<string>(), minimumAge = 18, prohibited = false }))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await Get(op, grandchild)).Rules.MinimumAge.ShouldBe(18);
        (await Get(op, child)).Rules.MinimumAge.ShouldBe(18);
    }

    [Fact]
    public async Task RN_TAX_05_Categoria_com_filhas_e_ocultada_e_sem_uso_e_apagada()
    {
        var op = Operator(api);
        var parent = await Create(op, "Com filha");
        await Create(op, "Filha", parent);
        var lonely = await Create(op, "Sozinha");

        var hidden = (await (await op.DeleteAsync($"/api/v1/admin/categories/{parent}")).Content.ReadFromJsonAsync<DeleteCategoryResultDto>())!;
        hidden.ShouldBe(new DeleteCategoryResultDto(false, true));
        (await Get(op, parent)).Hidden.ShouldBeTrue();

        var deleted = (await (await op.DeleteAsync($"/api/v1/admin/categories/{lonely}")).Content.ReadFromJsonAsync<DeleteCategoryResultDto>())!;
        deleted.ShouldBe(new DeleteCategoryResultDto(true, false));
    }

    [Fact]
    public async Task Sem_permissao_nao_administra_categorias()
    {
        var consumer = api.ClientFor(Guid.CreateVersion7());
        (await consumer.GetAsync("/api/v1/admin/categories?vertical=delivery")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
