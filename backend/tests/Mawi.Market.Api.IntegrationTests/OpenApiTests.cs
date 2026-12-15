using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>O contrato OpenAPI gera o cliente TypeScript (packages/api-client): não pode ter referência quebrada.</summary>
[Collection(ApiCollection.Name)]
public sealed class OpenApiTests(ApiFactory api)
{
    [Fact]
    public async Task OpenApi_nao_tem_referencias_quebradas()
    {
        var json = await api.CreateClient().GetStringAsync("/openapi/v1.json");
        // Bug do gerador do .NET 9: coleção repetida no mesmo DTO vira "$ref" para um caminho JSON em vez de um schema.
        json.ShouldNotContain("#/components/schemas/#");
    }
}
