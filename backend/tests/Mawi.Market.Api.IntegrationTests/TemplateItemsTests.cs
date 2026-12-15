using System.Net;
using System.Net.Http.Json;
using Mawi.Market.Application.Pagination;
using Mawi.Market.Modules.Template.Application;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class TemplateItemsTests(ApiFactory api)
{
    private const string Route = "/api/v1/seller/template/items";

    [Fact]
    public async Task Crud_completo_do_vendedor()
    {
        var client = api.ClientFor(Guid.CreateVersion7(), Guid.CreateVersion7());

        var created = await client.PostAsJsonAsync(Route, new { name = "Gás P13", priceCents = 11500 });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = await created.Content.ReadFromJsonAsync<Guid>();

        (await client.GetFromJsonAsync<TemplateItemDto>($"{Route}/{id}"))!.PriceCents.ShouldBe(11500);

        (await client.PutAsJsonAsync($"{Route}/{id}", new { name = "Gás P13 (troca)", priceCents = 11000 })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var list = await client.GetFromJsonAsync<PagedResult<TemplateItemDto>>($"{Route}?q=troca");
        list!.Items.ShouldHaveSingleItem().Name.ShouldBe("Gás P13 (troca)");

        (await client.DeleteAsync($"{Route}/{id}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await client.GetAsync($"{Route}/{id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Nome_duplicado_no_mesmo_vendedor_e_409_mas_outro_vendedor_pode_usar()
    {
        var a = api.ClientFor(Guid.CreateVersion7(), Guid.CreateVersion7());
        var b = api.ClientFor(Guid.CreateVersion7(), Guid.CreateVersion7());

        (await a.PostAsJsonAsync(Route, new { name = "Água 20 L", priceCents = 1200 })).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await a.PostAsJsonAsync(Route, new { name = "água 20 l", priceCents = 1300 })).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await b.PostAsJsonAsync(Route, new { name = "Água 20 L", priceCents = 1250 })).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Item_de_um_vendedor_nao_aparece_nem_pode_ser_alterado_por_outro()
    {
        var a = api.ClientFor(Guid.CreateVersion7(), Guid.CreateVersion7());
        var b = api.ClientFor(Guid.CreateVersion7(), Guid.CreateVersion7());
        var id = await (await a.PostAsJsonAsync(Route, new { name = "Pizza grande", priceCents = 5990 })).Content.ReadFromJsonAsync<Guid>();

        (await b.GetAsync($"{Route}/{id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await b.PutAsJsonAsync($"{Route}/{id}", new { name = "Tomado", priceCents = 1 })).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await b.DeleteAsync($"{Route}/{id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await b.GetFromJsonAsync<PagedResult<TemplateItemDto>>(Route))!.Items.ShouldNotContain(i => i.Id == id);
        (await a.GetFromJsonAsync<TemplateItemDto>($"{Route}/{id}"))!.Name.ShouldBe("Pizza grande");
    }

    [Fact]
    public async Task Validacao_retorna_400_com_problem_details()
    {
        var client = api.ClientFor(Guid.CreateVersion7(), Guid.CreateVersion7());
        var response = await client.PostAsJsonAsync(Route, new { name = "", priceCents = -1 });
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
    }
}
