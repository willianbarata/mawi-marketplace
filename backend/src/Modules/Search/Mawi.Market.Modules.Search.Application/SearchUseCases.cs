using System.Diagnostics;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Catalog.Contracts;
using Mawi.Market.Modules.Geo.Contracts;
using Mawi.Market.Modules.Reviews.Contracts;
using Mawi.Market.Modules.Search.Contracts;
using Mawi.Market.Modules.Search.Domain;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Modules.Taxonomy.Contracts;
using Mawi.Market.SharedKernel.Results;
using Microsoft.Extensions.Logging;

namespace Mawi.Market.Modules.Search.Application;

/// <summary>Porta do motor de busca (ADR-003): permite trocar Typesense por Meilisearch ou adaptador em memória.</summary>
public interface ISearchIndex
{
    Task RebuildAllAsync(
        IReadOnlyList<ProductSearchDocument> products,
        IReadOnlyList<StoreSearchDocument> stores,
        CancellationToken cancellationToken);

    Task UpsertProductAsync(ProductSearchDocument product, CancellationToken cancellationToken);

    Task DeleteProductAsync(Guid productId, CancellationToken cancellationToken);

    Task UpsertStoreAsync(StoreSearchDocument store, CancellationToken cancellationToken);

    Task DeleteStoreAsync(Guid sellerId, CancellationToken cancellationToken);

    Task<Result<ProductSearchPage>> SearchProductsAsync(ProductSearchCriteria criteria, CancellationToken cancellationToken);

    Task<Result<StoreSearchPage>> SearchStoresAsync(StoreSearchCriteria criteria, CancellationToken cancellationToken);
}

public sealed class SearchOptions
{
    public const string Section = "Search";

    public string TypesenseUrl { get; set; } = "http://127.0.0.1:8108";

    public string TypesenseApiKey { get; set; } = "mawi_market_dev";

    /// <summary>Prefixo das coleções no Typesense (RN-SRC-07: testes usam prefixo isolado).</summary>
    public string CollectionPrefix { get; set; } = "mawi_";
}

// ---------- DTOs ----------

public sealed record ProductSearchHitDto(
    Guid Id,
    Guid SellerId,
    string SellerSlug,
    string SellerName,
    string City,
    string State,
    string? District,
    Guid CategoryId,
    string CategoryName,
    string Name,
    string? Description,
    string? Brand,
    long PriceCents,
    long OriginalPriceCents,
    bool HasPromo,
    bool InStock,
    bool DeliversToday,
    double RatingAverage,
    string? ThumbUrl,
    double? DistanceKm);

public sealed record FacetBucketDto(string Value, int Count);

public sealed record PriceRangeFacetDto(long MinCents, long MaxCents);

public sealed record ProductSearchFacetsDto(
    IReadOnlyList<FacetBucketDto> Categories,
    IReadOnlyList<FacetBucketDto> Brands,
    int InStockCount,
    int DeliversTodayCount,
    PriceRangeFacetDto? PriceRange);

public sealed record ProductSearchResponseDto(
    int Total,
    int Page,
    int PageSize,
    IReadOnlyList<ProductSearchHitDto> Hits,
    ProductSearchFacetsDto Facets);

public sealed record StoreSearchHitDto(
    Guid Id,
    string Slug,
    string TradeName,
    string City,
    string State,
    string? District,
    bool DeliversToday,
    bool HasRetailProducts,
    double RatingAverage,
    int ReviewCount,
    string? LogoThumbUrl,
    double? DistanceKm);

public sealed record StoreSearchFacetsDto(
    IReadOnlyList<FacetBucketDto> Districts,
    int DeliversTodayCount,
    int HasRetailProductsCount);

public sealed record StoreSearchResponseDto(
    int Total,
    int Page,
    int PageSize,
    IReadOnlyList<StoreSearchHitDto> Hits,
    StoreSearchFacetsDto Facets);

public sealed record SuggestItemDto(string Kind, Guid Id, string Label, string? Subtitle, string? Slug, long? PriceCents);

public sealed record SearchSuggestDto(IReadOnlyList<SuggestItemDto> Items);

public sealed record ReindexResultDto(int ProductsIndexed, int StoresIndexed, long DurationMs);

// ---------- Consultas públicas ----------

public sealed record SearchProductsQuery(
    string? Q,
    string? Category,
    string? Brand,
    long? MinPriceCents,
    long? MaxPriceCents,
    bool InStockOnly,
    bool? DeliversToday,
    double? Lat,
    double? Lng,
    double? RadiusKm,
    string? Sort,
    int Page = 1,
    int PageSize = 20) : IQuery<ProductSearchResponseDto>;

internal sealed class SearchProductsHandler(ISearchIndex index) : IQueryHandler<SearchProductsQuery, ProductSearchResponseDto>
{
    public async Task<Result<ProductSearchResponseDto>> Handle(SearchProductsQuery request, CancellationToken cancellationToken)
    {
        var criteria = ProductSearchCriteria.Create(
            request.Q,
            request.Category,
            request.Brand,
            request.MinPriceCents,
            request.MaxPriceCents,
            request.InStockOnly,
            request.DeliversToday,
            request.Lat,
            request.Lng,
            request.RadiusKm,
            request.Sort,
            request.Page,
            request.PageSize);
        if (criteria.IsFailure)
        {
            return criteria.Error;
        }

        var result = await index.SearchProductsAsync(criteria.Value, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error;
        }

        var page = result.Value;
        return new ProductSearchResponseDto(
            page.Total,
            page.Page,
            page.PageSize,
            page.Hits.Select(h => new ProductSearchHitDto(
                h.Document.Id,
                h.Document.SellerId,
                h.Document.SellerSlug,
                h.Document.SellerName,
                h.Document.City,
                h.Document.State,
                h.Document.District,
                h.Document.CategoryId,
                h.Document.CategoryName,
                h.Document.Name,
                h.Document.Description,
                h.Document.Brand,
                h.Document.PriceCents,
                h.Document.OriginalPriceCents,
                h.Document.HasPromo,
                h.Document.InStock,
                h.Document.DeliversToday,
                h.Document.RatingAverage,
                h.Document.ThumbUrl,
                h.DistanceKm)).ToList(),
            new ProductSearchFacetsDto(
                page.Facets.Categories.Select(b => new FacetBucketDto(b.Value, b.Count)).ToList(),
                page.Facets.Brands.Select(b => new FacetBucketDto(b.Value, b.Count)).ToList(),
                page.Facets.InStockCount,
                page.Facets.DeliversTodayCount,
                page.Facets.PriceRange is { } pr ? new PriceRangeFacetDto(pr.MinCents, pr.MaxCents) : null));
    }
}

public sealed record SearchStoresQuery(
    string? Q,
    string? District,
    bool? DeliversToday,
    bool? HasRetailProducts,
    double? Lat,
    double? Lng,
    double? RadiusKm,
    string? Sort,
    int Page = 1,
    int PageSize = 20) : IQuery<StoreSearchResponseDto>;

internal sealed class SearchStoresHandler(ISearchIndex index) : IQueryHandler<SearchStoresQuery, StoreSearchResponseDto>
{
    public async Task<Result<StoreSearchResponseDto>> Handle(SearchStoresQuery request, CancellationToken cancellationToken)
    {
        var criteria = StoreSearchCriteria.Create(
            request.Q,
            request.District,
            request.DeliversToday,
            request.HasRetailProducts,
            request.Lat,
            request.Lng,
            request.RadiusKm,
            request.Sort,
            request.Page,
            request.PageSize);
        if (criteria.IsFailure)
        {
            return criteria.Error;
        }

        var result = await index.SearchStoresAsync(criteria.Value, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error;
        }

        var page = result.Value;
        return new StoreSearchResponseDto(
            page.Total,
            page.Page,
            page.PageSize,
            page.Hits.Select(h => new StoreSearchHitDto(
                h.Document.Id,
                h.Document.Slug,
                h.Document.TradeName,
                h.Document.City,
                h.Document.State,
                h.Document.District,
                h.Document.DeliversToday,
                h.Document.HasRetailProducts,
                h.Document.RatingAverage,
                h.Document.ReviewCount,
                h.Document.LogoThumbUrl,
                h.DistanceKm)).ToList(),
            new StoreSearchFacetsDto(
                page.Facets.Districts.Select(b => new FacetBucketDto(b.Value, b.Count)).ToList(),
                page.Facets.DeliversTodayCount,
                page.Facets.HasRetailProductsCount));
    }
}

public sealed record SearchSuggestQuery(string? Q, int Limit = 8) : IQuery<SearchSuggestDto>;

internal sealed class SearchSuggestHandler(ISearchIndex index) : IQueryHandler<SearchSuggestQuery, SearchSuggestDto>
{
    public async Task<Result<SearchSuggestDto>> Handle(SearchSuggestQuery request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Q))
        {
            return new SearchSuggestDto([]);
        }

        var limit = Math.Clamp(request.Limit <= 0 ? 8 : request.Limit, 1, 8);
        var prodLimit = Math.Max(1, limit - 2);
        var storeLimit = Math.Max(1, limit - prodLimit);

        var prodCriteria = ProductSearchCriteria.Create(request.Q, null, null, null, null, false, null, null, null, null, ProductSortModes.Relevance, 1, prodLimit).Value;
        var storeCriteria = StoreSearchCriteria.Create(request.Q, null, null, null, null, null, null, StoreSortModes.Relevance, 1, storeLimit).Value;

        var productsTask = index.SearchProductsAsync(prodCriteria, cancellationToken);
        var storesTask = index.SearchStoresAsync(storeCriteria, cancellationToken);
        await Task.WhenAll(productsTask, storesTask);

        var items = new List<SuggestItemDto>(limit);
        if (productsTask.Result.IsSuccess)
        {
            items.AddRange(productsTask.Result.Value.Hits.Select(h => new SuggestItemDto(
                "product", h.Document.Id, h.Document.Name, h.Document.SellerName, h.Document.SellerSlug, h.Document.PriceCents)));
        }

        if (storesTask.Result.IsSuccess)
        {
            items.AddRange(storesTask.Result.Value.Hits.Select(h => new SuggestItemDto(
                "store", h.Document.Id, h.Document.TradeName, h.Document.District ?? h.Document.City, h.Document.Slug, null)));
        }

        return new SearchSuggestDto(items.Take(limit).ToList());
    }
}

// ---------- Reindexação completa & sincronização incremental ----------

public sealed record ReindexSearchCommand : ICommand<ReindexResultDto>;

internal sealed class ReindexSearchHandler(ISearchReindexer reindexer, ICurrentUser user) : ICommandHandler<ReindexSearchCommand, ReindexResultDto>
{
    public async Task<Result<ReindexResultDto>> Handle(ReindexSearchCommand request, CancellationToken cancellationToken)
    {
        if (!user.HasPermission(SearchPermissions.Reindex))
        {
            return Error.Forbidden("search.forbidden", "Sua conta não tem permissão para reindexar a busca.");
        }

        var summary = await reindexer.ReindexAllAsync(cancellationToken);
        return new ReindexResultDto(summary.ProductsIndexed, summary.StoresIndexed, summary.DurationMs);
    }
}

internal sealed class SearchIndexer(
    ISearchIndex index,
    ICatalogSearchSource catalog,
    ISellerSearchSource sellers,
    IGeoSearchSource geo,
    ICategoryDirectory categories,
    IReviewsSearchSource reviews,
    ILogger<SearchIndexer> logger) : ISearchReindexer
{
    public async Task<SearchReindexSummary> ReindexAllAsync(CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        var visibleSellers = await sellers.ListVisibleSellersAsync(cancellationToken);
        var sellerById = visibleSellers.ToDictionary(s => s.SellerId);
        var origins = await geo.ListSellerOriginsAsync(cancellationToken);
        var ratings = await reviews.ListStoreRatingsAsync(cancellationToken);
        var storeCategories = (await categories.ListByVerticalAsync("stores", cancellationToken))
            .ToDictionary(c => c.Id, c => c.Name);

        var publishedProducts = await catalog.ListPublishedProductsAsync(cancellationToken);
        var productDocs = new List<ProductSearchDocument>(publishedProducts.Count);
        var sellersWithProducts = new HashSet<Guid>();

        foreach (var p in publishedProducts)
        {
            if (!sellerById.TryGetValue(p.SellerId, out var seller))
            {
                continue;
            }

            sellersWithProducts.Add(p.SellerId);
            origins.TryGetValue(p.SellerId, out var origin);
            ratings.TryGetValue(p.SellerId, out var rating);
            var catName = storeCategories.GetValueOrDefault(p.CategoryId, "Outros");

            productDocs.Add(new ProductSearchDocument(
                p.ProductId,
                seller.SellerId,
                seller.Slug,
                seller.TradeName,
                seller.City,
                seller.State,
                seller.District,
                origin?.Latitude,
                origin?.Longitude,
                p.CategoryId,
                catName,
                p.Name,
                p.Description,
                p.Brand,
                p.PriceCents,
                p.OriginalPriceCents,
                p.HasPromo,
                p.InStock,
                origin?.HasDeliveryZone ?? false,
                rating?.Average ?? 0,
                p.ThumbUrl,
                p.UpdatedAt.ToUnixTimeSeconds()));
        }

        var storeDocs = visibleSellers.Select(s =>
        {
            origins.TryGetValue(s.SellerId, out var origin);
            ratings.TryGetValue(s.SellerId, out var rating);
            return new StoreSearchDocument(
                s.SellerId,
                s.Slug,
                s.TradeName,
                s.City,
                s.State,
                s.District,
                origin?.Latitude,
                origin?.Longitude,
                origin?.HasDeliveryZone ?? false,
                sellersWithProducts.Contains(s.SellerId),
                rating?.Average ?? 0,
                rating?.Count ?? 0,
                s.LogoThumbUrl,
                s.UpdatedAt.ToUnixTimeSeconds());
        }).ToList();

        await index.RebuildAllAsync(productDocs, storeDocs, cancellationToken);
        sw.Stop();
        logger.LogInformation("Reindexação de busca concluída: {Products} produtos e {Stores} lojas em {Ms} ms", productDocs.Count, storeDocs.Count, sw.ElapsedMilliseconds);
        return new SearchReindexSummary(productDocs.Count, storeDocs.Count, sw.ElapsedMilliseconds);
    }

    public async Task SyncProductAsync(Guid productId, bool deleted, CancellationToken cancellationToken)
    {
        if (deleted)
        {
            await index.DeleteProductAsync(productId, cancellationToken);
            return;
        }

        var product = await catalog.GetPublishedProductAsync(productId, cancellationToken);
        if (product is null)
        {
            await index.DeleteProductAsync(productId, cancellationToken);
            return;
        }

        var seller = await sellers.GetVisibleSellerAsync(product.SellerId, cancellationToken);
        if (seller is null)
        {
            await index.DeleteProductAsync(productId, cancellationToken);
            return;
        }

        var origin = await geo.GetSellerOriginAsync(seller.SellerId, cancellationToken);
        var rating = await reviews.GetStoreRatingAsync(seller.SellerId, cancellationToken);
        var category = await categories.GetAsync(product.CategoryId, cancellationToken);

        var doc = new ProductSearchDocument(
            product.ProductId,
            seller.SellerId,
            seller.Slug,
            seller.TradeName,
            seller.City,
            seller.State,
            seller.District,
            origin?.Latitude,
            origin?.Longitude,
            product.CategoryId,
            category?.Name ?? "Outros",
            product.Name,
            product.Description,
            product.Brand,
            product.PriceCents,
            product.OriginalPriceCents,
            product.HasPromo,
            product.InStock,
            origin?.HasDeliveryZone ?? false,
            rating?.Average ?? 0,
            product.ThumbUrl,
            product.UpdatedAt.ToUnixTimeSeconds());

        await index.UpsertProductAsync(doc, cancellationToken);
    }

    public async Task SyncSellerAsync(Guid sellerId, CancellationToken cancellationToken)
    {
        var seller = await sellers.GetVisibleSellerAsync(sellerId, cancellationToken);
        if (seller is null)
        {
            await index.DeleteStoreAsync(sellerId, cancellationToken);
            return;
        }

        var origin = await geo.GetSellerOriginAsync(sellerId, cancellationToken);
        var rating = await reviews.GetStoreRatingAsync(sellerId, cancellationToken);
        var products = await catalog.ListPublishedProductsAsync(cancellationToken);
        var hasRetail = products.Any(p => p.SellerId == sellerId);

        var doc = new StoreSearchDocument(
            seller.SellerId,
            seller.Slug,
            seller.TradeName,
            seller.City,
            seller.State,
            seller.District,
            origin?.Latitude,
            origin?.Longitude,
            origin?.HasDeliveryZone ?? false,
            hasRetail,
            rating?.Average ?? 0,
            rating?.Count ?? 0,
            seller.LogoThumbUrl,
            seller.UpdatedAt.ToUnixTimeSeconds());

        await index.UpsertStoreAsync(doc, cancellationToken);
    }
}

internal sealed class SearchEventHandlers(SearchIndexer indexer, ILogger<SearchEventHandlers> logger)
    : IIntegrationEventHandler<ProductSearchChangedIntegrationEvent>,
      IIntegrationEventHandler<SellerSearchChangedIntegrationEvent>
{
    public async Task Handle(ProductSearchChangedIntegrationEvent e, CancellationToken cancellationToken)
    {
        try
        {
            await indexer.SyncProductAsync(e.ProductId, e.Deleted, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Falha ao sincronizar produto {ProductId} no índice de busca", e.ProductId);
        }
    }

    public async Task Handle(SellerSearchChangedIntegrationEvent e, CancellationToken cancellationToken)
    {
        try
        {
            await indexer.SyncSellerAsync(e.StoreId, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Falha ao sincronizar loja {SellerId} no índice de busca", e.StoreId);
        }
    }
}
