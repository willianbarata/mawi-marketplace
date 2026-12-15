using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Web.Sellers;
using System.Net.Http.Json;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>
/// Suíte de isolamento entre vendedores (docs/60 §1, CLAUDE.md regra 5): descobre por reflexão TODO endpoint marcado
/// com RequireSeller e confere que ele não funciona sem vendedor, nem com um vendedor do qual o usuário não faz parte.
/// Endpoint novo entra sozinho nesta suíte.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class SellerIsolationTests(ApiFactory api)
{
    [Fact]
    public void Existem_endpoints_de_vendedor_descobertos() => SellerEndpoints().ShouldNotBeEmpty();

    [Fact]
    public async Task Todo_endpoint_de_vendedor_exige_login()
    {
        var anonymous = api.CreateClient();
        foreach (var (method, path, _) in SellerEndpoints())
        {
            var response = await anonymous.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, $"{method} {path}");
        }
    }

    [Fact]
    public async Task Todo_endpoint_de_vendedor_recusa_vendedor_alheio_e_falta_de_cabecalho()
    {
        var mine = Guid.CreateVersion7();
        var someoneElses = Guid.CreateVersion7();
        var withoutHeader = api.ClientFor(Guid.CreateVersion7());
        var client = api.ClientFor(Guid.CreateVersion7(), mine);
        client.DefaultRequestHeaders.Remove(SellerScopeExtensions.Header);
        client.DefaultRequestHeaders.Add(SellerScopeExtensions.Header, someoneElses.ToString());

        foreach (var (method, path, upload) in SellerEndpoints())
        {
            (await withoutHeader.SendAsync(Request(method, path, upload))).StatusCode.ShouldBe(HttpStatusCode.BadRequest, $"{method} {path} sem cabeçalho");
            (await client.SendAsync(Request(method, path, upload))).StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{method} {path} com vendedor alheio");
        }
    }

    /// <summary>Rotas de upload recebem multipart de verdade, para a checagem do vendedor ser a que responde.</summary>
    private static HttpRequestMessage Request(string method, string path, bool upload) =>
        new(new HttpMethod(method), path)
        {
            Content = upload ? FilesTests.Upload(FilesTests.TinyPng(), "x.png") : method is "POST" or "PUT" or "PATCH" ? JsonContent.Create(new { }) : null,
        };

    private List<(string Method, string Path, bool Upload)> SellerEndpoints() =>
        api.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<SellerScopedMetadata>() is not null)
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                .Select(m => (m, "/" + FillRoute(e.RoutePattern.RawText!.TrimStart('/')),
                    e.Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Http.Metadata.IAcceptsMetadata>().Any(a => a.ContentTypes.Contains("multipart/form-data")))))
            .ToList();

    private static string FillRoute(string pattern) =>
        System.Text.RegularExpressions.Regex.Replace(pattern, @"\{[^}]+\}", Guid.CreateVersion7().ToString());
}
