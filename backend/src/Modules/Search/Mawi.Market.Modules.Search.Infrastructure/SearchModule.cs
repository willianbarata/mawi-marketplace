using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Application;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Search.Application;
using Mawi.Market.Modules.Search.Contracts;
using Mawi.Market.Web;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Modules;

namespace Mawi.Market.Modules.Search.Infrastructure;

/// <summary>Módulo search: índice de produtos e lojas com facetas e distância (SPEC-SRC-001, ADR-003).</summary>
public sealed class SearchModule : IModule
{
    public string Code => SearchModuleInfo.Code;

    public bool IsCore => true;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(SearchOptions.Section).Get<SearchOptions>() ?? new SearchOptions();
        services.AddSingleton(options);
        services.AddHttpClient(TypesenseSearchIndex.ClientName, client =>
        {
            var baseUrl = options.TypesenseUrl.TrimEnd('/') + "/";
            client.BaseAddress = new Uri(baseUrl);
            client.DefaultRequestHeaders.Add("X-TYPESENSE-API-KEY", options.TypesenseApiKey);
            client.Timeout = TimeSpan.FromSeconds(10);
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            MaxConnectionsPerServer = 256,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        });
        services.AddSingleton<ISearchIndex, TypesenseSearchIndex>();
        services.AddScoped<SearchIndexer>();
        services.AddScoped<ISearchReindexer>(sp => sp.GetRequiredService<SearchIndexer>());
        services.AddHandlersFromAssembly(typeof(ISearchIndex).Assembly);
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        var pub = api.MapGroup("/public/search").WithTags("Public").AllowAnonymous().RequireRateLimiting(WebComposition.PublicRateLimit);

        pub.MapGet("/products", async (
                string? q,
                string? category,
                string? brand,
                long? minPriceCents,
                long? maxPriceCents,
                bool? inStockOnly,
                bool? deliversToday,
                double? lat,
                double? lng,
                double? radiusKm,
                string? sort,
                int? page,
                int? pageSize,
                IDispatcher d,
                CancellationToken ct) =>
                (await d.Send(new SearchProductsQuery(
                    q, category, brand, minPriceCents, maxPriceCents,
                    inStockOnly ?? false, deliversToday, lat, lng, radiusKm,
                    sort, page ?? 1, pageSize ?? 20), ct)).ToHttp())
            .CacheOutput(PublicCache.Short)
            .Produces<ProductSearchResponseDto>()
            .ProducesValidationProblem()
            .WithName("SearchProducts");

        pub.MapGet("/stores", async (
                string? q,
                string? district,
                bool? deliversToday,
                bool? hasRetailProducts,
                double? lat,
                double? lng,
                double? radiusKm,
                string? sort,
                int? page,
                int? pageSize,
                IDispatcher d,
                CancellationToken ct) =>
                (await d.Send(new SearchStoresQuery(
                    q, district, deliversToday, hasRetailProducts, lat, lng, radiusKm,
                    sort, page ?? 1, pageSize ?? 20), ct)).ToHttp())
            .CacheOutput(PublicCache.Short)
            .Produces<StoreSearchResponseDto>()
            .ProducesValidationProblem()
            .WithName("SearchStores");

        pub.MapGet("/listings", async (
                string? q,
                Guid? categoryId,
                string? city,
                string? state,
                string? condition,
                bool? acceptsTrade,
                long? minPriceCents,
                long? maxPriceCents,
                [FromQuery(Name = "attr")] string[]? attr,
                double? lat,
                double? lng,
                double? radiusKm,
                string? sort,
                int? page,
                int? pageSize,
                IDispatcher d,
                CancellationToken ct) =>
                (await d.Send(new SearchListingsQuery(
                    q, categoryId, city, state, condition, acceptsTrade,
                    minPriceCents, maxPriceCents, attr, lat, lng, radiusKm,
                    sort, page ?? 1, pageSize ?? 20), ct)).ToHttp())
            .CacheOutput(PublicCache.Short)
            .Produces<ListingSearchResponseDto>()
            .ProducesValidationProblem()
            .WithName("SearchListings");

        pub.MapGet("/suggest", async (string? q, int? limit, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new SearchSuggestQuery(q, limit ?? 8), ct)).ToHttp())
            .CacheOutput(PublicCache.Short)
            .Produces<SearchSuggestDto>()
            .WithName("SearchSuggest");

        api.MapPost("/admin/search/reindex", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ReindexSearchCommand(), ct)).ToHttp())
            .WithTags("Backoffice")
            .RequirePermission(SearchPermissions.Reindex)
            .Produces<ReindexResultDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("ReindexSearch");
    }
}
