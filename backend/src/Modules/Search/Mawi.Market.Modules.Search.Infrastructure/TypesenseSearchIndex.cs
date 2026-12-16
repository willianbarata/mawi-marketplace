using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Mawi.Market.Modules.Search.Application;
using Mawi.Market.Modules.Search.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Search.Infrastructure;

/// <summary>Construção determinística de filtros e ordenação Typesense (coberta por testes unitários).</summary>
internal static class TypesenseQueryBuilder
{
    public static string Escape(string value) => $"`{value.Replace("`", string.Empty, StringComparison.Ordinal)}`";

    public static string? ProductFilter(ProductSearchCriteria c)
    {
        var parts = new List<string>();
        if (c.Category is not null)
        {
            parts.Add(Guid.TryParse(c.Category, out var catId)
                ? $"category_id:={Escape(catId.ToString())}"
                : $"category_name:={Escape(c.Category)}");
        }

        if (c.Brand is not null)
        {
            parts.Add($"brand:={Escape(c.Brand)}");
        }

        if (c.MinPriceCents is { } min)
        {
            parts.Add($"price_cents:>={min.ToString(CultureInfo.InvariantCulture)}");
        }

        if (c.MaxPriceCents is { } max)
        {
            parts.Add($"price_cents:<={max.ToString(CultureInfo.InvariantCulture)}");
        }

        if (c.InStockOnly)
        {
            parts.Add("in_stock:=true");
        }

        if (c.DeliversToday is { } dt)
        {
            parts.Add($"delivers_today:={(dt ? "true" : "false")}");
        }

        if (c.Latitude is { } lat && c.Longitude is { } lng && c.RadiusKm is { } radius)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"location:({lat}, {lng}, {radius} km)"));
        }

        return parts.Count == 0 ? null : string.Join(" && ", parts);
    }

    public static string ProductSort(ProductSearchCriteria c) => c.Sort switch
    {
        ProductSortModes.PriceAsc => "price_cents:asc",
        ProductSortModes.PriceDesc => "price_cents:desc",
        ProductSortModes.Rating => "rating_average:desc,updated_at:desc",
        ProductSortModes.Distance when c.Latitude is { } lat && c.Longitude is { } lng =>
            string.Create(CultureInfo.InvariantCulture, $"location({lat}, {lng}):asc"),
        _ => c.Query == "*" ? "updated_at:desc" : "_text_match:desc,in_stock:desc,rating_average:desc",
    };

    public static string? StoreFilter(StoreSearchCriteria c)
    {
        var parts = new List<string>();
        if (c.District is not null)
        {
            parts.Add($"district:={Escape(c.District)}");
        }

        if (c.DeliversToday is { } dt)
        {
            parts.Add($"delivers_today:={(dt ? "true" : "false")}");
        }

        if (c.HasRetailProducts is { } hr)
        {
            parts.Add($"has_retail_products:={(hr ? "true" : "false")}");
        }

        if (c.Latitude is { } lat && c.Longitude is { } lng && c.RadiusKm is { } radius)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"location:({lat}, {lng}, {radius} km)"));
        }

        return parts.Count == 0 ? null : string.Join(" && ", parts);
    }

    public static string StoreSort(StoreSearchCriteria c) => c.Sort switch
    {
        StoreSortModes.Rating => "rating_average:desc,review_count:desc",
        StoreSortModes.Distance when c.Latitude is { } lat && c.Longitude is { } lng =>
            string.Create(CultureInfo.InvariantCulture, $"location({lat}, {lng}):asc"),
        _ => c.Query == "*" ? "rating_average:desc,updated_at:desc" : "_text_match:desc,rating_average:desc",
    };

    public static string? ListingFilter(ListingSearchCriteria c)
    {
        var parts = new List<string>();
        if (c.CategoryId is { } catId)
        {
            parts.Add($"category_id:={Escape(catId.ToString("D"))}");
        }

        if (c.City is not null)
        {
            parts.Add($"city:={Escape(c.City)}");
        }

        if (c.State is not null)
        {
            parts.Add($"state:={Escape(c.State)}");
        }

        if (c.Condition is not null)
        {
            parts.Add($"condition:={Escape(c.Condition)}");
        }

        if (c.AcceptsTrade is { } at)
        {
            parts.Add($"accepts_trade:={(at ? "true" : "false")}");
        }

        if (c.MinPriceCents is { } min)
        {
            parts.Add($"price_cents:>={min.ToString(CultureInfo.InvariantCulture)}");
        }

        if (c.MaxPriceCents is { } max)
        {
            parts.Add($"price_cents:<={max.ToString(CultureInfo.InvariantCulture)}");
        }

        foreach (var pair in c.AttributePairs)
        {
            parts.Add($"attribute_pairs:={Escape(pair)}");
        }

        if (c.Latitude is { } lat && c.Longitude is { } lng && c.RadiusKm is { } radius)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"location:({lat}, {lng}, {radius} km)"));
        }

        return parts.Count == 0 ? null : string.Join(" && ", parts);
    }

    public static string ListingSort(ListingSearchCriteria c) => c.Sort switch
    {
        ListingSortModes.PriceAsc => "price_cents:asc,published_at:desc",
        ListingSortModes.Recent => "boost_rank:desc,published_at:desc",
        ListingSortModes.Nearest when c.Latitude is { } lat && c.Longitude is { } lng =>
            string.Create(CultureInfo.InvariantCulture, $"location({lat}, {lng}):asc"),
        _ => c.Query == "*" ? "boost_rank:desc,published_at:desc" : "boost_rank:desc,_text_match:desc,published_at:desc",
    };
}

/// <summary>Adaptador Typesense v27 sobre API REST com HttpClient nativo (ADR-003, zero dependências extras).</summary>
internal sealed class TypesenseSearchIndex(IHttpClientFactory httpFactory, SearchOptions options, ILogger<TypesenseSearchIndex> logger) : ISearchIndex
{
    public const string ClientName = "Typesense";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly SemaphoreSlim _initLock = new(1, 1);
    private volatile bool _initialized;

    private HttpClient Client() => httpFactory.CreateClient(ClientName);

    private string ProductsCollection => $"{options.CollectionPrefix}products";

    private string StoresCollection => $"{options.CollectionPrefix}stores";

    private string ListingsCollection => $"{options.CollectionPrefix}listings";

    public async Task RebuildAllAsync(
        IReadOnlyList<ProductSearchDocument> products,
        IReadOnlyList<StoreSearchDocument> stores,
        IReadOnlyList<ListingSearchDocument> listings,
        CancellationToken cancellationToken)
    {
        await _initLock.WaitAsync(cancellationToken);
        try
        {
            await DropCollectionIfExistsAsync(ProductsCollection, cancellationToken);
            await DropCollectionIfExistsAsync(StoresCollection, cancellationToken);
            await DropCollectionIfExistsAsync(ListingsCollection, cancellationToken);
            await CreateProductsCollectionAsync(cancellationToken);
            await CreateStoresCollectionAsync(cancellationToken);
            await CreateListingsCollectionAsync(cancellationToken);
            _initialized = true;
        }
        finally
        {
            _initLock.Release();
        }

        if (products.Count > 0)
        {
            await ImportJsonlAsync(ProductsCollection, products.Select(ToWire), cancellationToken);
        }

        if (stores.Count > 0)
        {
            await ImportJsonlAsync(StoresCollection, stores.Select(ToWire), cancellationToken);
        }

        if (listings.Count > 0)
        {
            await ImportJsonlAsync(ListingsCollection, listings.Select(ToWire), cancellationToken);
        }
    }

    public async Task UpsertProductAsync(ProductSearchDocument product, CancellationToken cancellationToken)
    {
        await EnsureCollectionsAsync(cancellationToken);
        using var resp = await Client().PostAsJsonAsync($"collections/{ProductsCollection}/documents?action=upsert", ToWire(product), JsonOptions, cancellationToken);
        resp.EnsureSuccessStatusCode();
    }

    public async Task DeleteProductAsync(Guid productId, CancellationToken cancellationToken)
    {
        await EnsureCollectionsAsync(cancellationToken);
        using var resp = await Client().DeleteAsync($"collections/{ProductsCollection}/documents/{productId:D}", cancellationToken);
        if (resp.StatusCode != HttpStatusCode.NotFound)
        {
            resp.EnsureSuccessStatusCode();
        }
    }

    public async Task UpsertStoreAsync(StoreSearchDocument store, CancellationToken cancellationToken)
    {
        await EnsureCollectionsAsync(cancellationToken);
        using var resp = await Client().PostAsJsonAsync($"collections/{StoresCollection}/documents?action=upsert", ToWire(store), JsonOptions, cancellationToken);
        resp.EnsureSuccessStatusCode();
    }

    public async Task DeleteStoreAsync(Guid sellerId, CancellationToken cancellationToken)
    {
        await EnsureCollectionsAsync(cancellationToken);
        using var resp = await Client().DeleteAsync($"collections/{StoresCollection}/documents/{sellerId:D}", cancellationToken);
        if (resp.StatusCode != HttpStatusCode.NotFound)
        {
            resp.EnsureSuccessStatusCode();
        }
    }

    public async Task UpsertListingAsync(ListingSearchDocument listing, CancellationToken cancellationToken)
    {
        await EnsureCollectionsAsync(cancellationToken);
        using var resp = await Client().PostAsJsonAsync($"collections/{ListingsCollection}/documents?action=upsert", ToWire(listing), JsonOptions, cancellationToken);
        resp.EnsureSuccessStatusCode();
    }

    public async Task DeleteListingAsync(Guid listingId, CancellationToken cancellationToken)
    {
        await EnsureCollectionsAsync(cancellationToken);
        using var resp = await Client().DeleteAsync($"collections/{ListingsCollection}/documents/{listingId:D}", cancellationToken);
        if (resp.StatusCode != HttpStatusCode.NotFound)
        {
            resp.EnsureSuccessStatusCode();
        }
    }

    public async Task<Result<ProductSearchPage>> SearchProductsAsync(ProductSearchCriteria criteria, CancellationToken cancellationToken)
    {
        try
        {
            await EnsureCollectionsAsync(cancellationToken);
            var qs = new Dictionary<string, string>
            {
                ["q"] = criteria.Query,
                ["query_by"] = "name,brand,category_name,description,seller_name",
                ["facet_by"] = "category_name,brand,in_stock,delivers_today,price_cents",
                ["max_facet_values"] = "30",
                ["sort_by"] = TypesenseQueryBuilder.ProductSort(criteria),
                ["page"] = criteria.Page.ToString(CultureInfo.InvariantCulture),
                ["per_page"] = criteria.PageSize.ToString(CultureInfo.InvariantCulture),
                ["num_typos"] = "2",
                ["prefix"] = "true",
            };
            if (TypesenseQueryBuilder.ProductFilter(criteria) is { } filter)
            {
                qs["filter_by"] = filter;
            }

            var url = $"collections/{ProductsCollection}/documents/search?{ToQueryString(qs)}";
            using var resp = await Client().GetAsync(url, cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(cancellationToken);
                logger.LogWarning("Typesense retornou {Status} em SearchProducts: {Body}", resp.StatusCode, body);
                return SearchErrors.EngineUnavailable;
            }

            var parsed = await resp.Content.ReadFromJsonAsync<TsSearchResponse<TsProductDoc>>(JsonOptions, cancellationToken);
            if (parsed is null)
            {
                return SearchErrors.EngineUnavailable;
            }

            var hits = (parsed.Hits ?? [])
                .Where(h => h.Document is not null)
                .Select(h =>
                {
                    var doc = FromWire(h.Document!);
                    var dist = GeoDistance.BetweenKm(criteria.Latitude, criteria.Longitude, doc.Latitude, doc.Longitude);
                    return new SearchHit<ProductSearchDocument>(doc, dist);
                })
                .ToList();

            var facets = ParseProductFacets(parsed.FacetCounts);
            return new ProductSearchPage(parsed.Found, criteria.Page, criteria.PageSize, hits, facets);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Typesense indisponível em SearchProducts");
            return SearchErrors.EngineUnavailable;
        }
    }

    public async Task<Result<StoreSearchPage>> SearchStoresAsync(StoreSearchCriteria criteria, CancellationToken cancellationToken)
    {
        try
        {
            await EnsureCollectionsAsync(cancellationToken);
            var qs = new Dictionary<string, string>
            {
                ["q"] = criteria.Query,
                ["query_by"] = "trade_name,district,city",
                ["facet_by"] = "district,delivers_today,has_retail_products",
                ["max_facet_values"] = "30",
                ["sort_by"] = TypesenseQueryBuilder.StoreSort(criteria),
                ["page"] = criteria.Page.ToString(CultureInfo.InvariantCulture),
                ["per_page"] = criteria.PageSize.ToString(CultureInfo.InvariantCulture),
                ["num_typos"] = "2",
                ["prefix"] = "true",
            };
            if (TypesenseQueryBuilder.StoreFilter(criteria) is { } filter)
            {
                qs["filter_by"] = filter;
            }

            var url = $"collections/{StoresCollection}/documents/search?{ToQueryString(qs)}";
            using var resp = await Client().GetAsync(url, cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(cancellationToken);
                logger.LogWarning("Typesense retornou {Status} em SearchStores: {Body}", resp.StatusCode, body);
                return SearchErrors.EngineUnavailable;
            }

            var parsed = await resp.Content.ReadFromJsonAsync<TsSearchResponse<TsStoreDoc>>(JsonOptions, cancellationToken);
            if (parsed is null)
            {
                return SearchErrors.EngineUnavailable;
            }

            var hits = (parsed.Hits ?? [])
                .Where(h => h.Document is not null)
                .Select(h =>
                {
                    var doc = FromWire(h.Document!);
                    var dist = GeoDistance.BetweenKm(criteria.Latitude, criteria.Longitude, doc.Latitude, doc.Longitude);
                    return new SearchHit<StoreSearchDocument>(doc, dist);
                })
                .ToList();

            var facets = ParseStoreFacets(parsed.FacetCounts);
            return new StoreSearchPage(parsed.Found, criteria.Page, criteria.PageSize, hits, facets);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Typesense indisponível em SearchStores");
            return SearchErrors.EngineUnavailable;
        }
    }

    public async Task<Result<ListingSearchPage>> SearchListingsAsync(ListingSearchCriteria criteria, CancellationToken cancellationToken)
    {
        try
        {
            await EnsureCollectionsAsync(cancellationToken);
            var qs = new Dictionary<string, string>
            {
                ["q"] = criteria.Query,
                ["query_by"] = "title,description,category_name,district,city,attribute_pairs",
                ["facet_by"] = "category_name,condition,attribute_pairs,price_cents",
                ["max_facet_values"] = "30",
                ["sort_by"] = TypesenseQueryBuilder.ListingSort(criteria),
                ["page"] = criteria.Page.ToString(CultureInfo.InvariantCulture),
                ["per_page"] = criteria.PageSize.ToString(CultureInfo.InvariantCulture),
                ["num_typos"] = "2",
                ["prefix"] = "true",
            };
            if (TypesenseQueryBuilder.ListingFilter(criteria) is { } filter)
            {
                qs["filter_by"] = filter;
            }

            var url = $"collections/{ListingsCollection}/documents/search?{ToQueryString(qs)}";
            using var resp = await Client().GetAsync(url, cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(cancellationToken);
                logger.LogWarning("Typesense retornou {Status} em SearchListings: {Body}", resp.StatusCode, body);
                return SearchErrors.EngineUnavailable;
            }

            var parsed = await resp.Content.ReadFromJsonAsync<TsSearchResponse<TsListingDoc>>(JsonOptions, cancellationToken);
            if (parsed is null)
            {
                return SearchErrors.EngineUnavailable;
            }

            var hits = (parsed.Hits ?? [])
                .Where(h => h.Document is not null)
                .Select(h =>
                {
                    var doc = FromWire(h.Document!);
                    var dist = GeoDistance.BetweenKm(criteria.Latitude, criteria.Longitude, doc.Latitude, doc.Longitude);
                    return new SearchHit<ListingSearchDocument>(doc, dist);
                })
                .ToList();

            var facets = ParseListingFacets(parsed.FacetCounts);
            return new ListingSearchPage(parsed.Found, criteria.Page, criteria.PageSize, hits, facets);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Typesense indisponível em SearchListings");
            return SearchErrors.EngineUnavailable;
        }
    }

    private async Task EnsureCollectionsAsync(CancellationToken cancellationToken)
    {
        if (_initialized)
        {
            return;
        }

        await _initLock.WaitAsync(cancellationToken);
        try
        {
            if (_initialized)
            {
                return;
            }

            if (!await CollectionExistsAsync(ProductsCollection, cancellationToken))
            {
                await CreateProductsCollectionAsync(cancellationToken);
            }

            if (!await CollectionExistsAsync(StoresCollection, cancellationToken))
            {
                await CreateStoresCollectionAsync(cancellationToken);
            }

            if (!await CollectionExistsAsync(ListingsCollection, cancellationToken))
            {
                await CreateListingsCollectionAsync(cancellationToken);
            }

            _initialized = true;
        }
        finally
        {
            _initLock.Release();
        }
    }

    private async Task<bool> CollectionExistsAsync(string name, CancellationToken cancellationToken)
    {
        using var resp = await Client().GetAsync($"collections/{name}", cancellationToken);
        return resp.StatusCode == HttpStatusCode.OK;
    }

    private async Task DropCollectionIfExistsAsync(string name, CancellationToken cancellationToken)
    {
        using var resp = await Client().DeleteAsync($"collections/{name}", cancellationToken);
        if (resp.StatusCode != HttpStatusCode.NotFound)
        {
            resp.EnsureSuccessStatusCode();
        }
    }

    private async Task CreateProductsCollectionAsync(CancellationToken cancellationToken)
    {
        var schema = new
        {
            name = ProductsCollection,
            fields = new object[]
            {
                new { name = "seller_id", type = "string", facet = true },
                new { name = "seller_slug", type = "string", index = false },
                new { name = "seller_name", type = "string" },
                new { name = "city", type = "string", facet = true },
                new { name = "state", type = "string", facet = true },
                new { name = "district", type = "string", facet = true, optional = true },
                new { name = "location", type = "geopoint", optional = true },
                new { name = "category_id", type = "string", facet = true },
                new { name = "category_name", type = "string", facet = true },
                new { name = "name", type = "string" },
                new { name = "description", type = "string", optional = true },
                new { name = "brand", type = "string", facet = true, optional = true },
                new { name = "price_cents", type = "int64", facet = true, sort = true },
                new { name = "original_price_cents", type = "int64" },
                new { name = "has_promo", type = "bool", facet = true },
                new { name = "in_stock", type = "bool", facet = true },
                new { name = "delivers_today", type = "bool", facet = true },
                new { name = "rating_average", type = "float", sort = true },
                new { name = "thumb_url", type = "string", optional = true, index = false },
                new { name = "updated_at", type = "int64", sort = true },
            },
        };
        using var resp = await Client().PostAsJsonAsync("collections", schema, cancellationToken);
        if (resp.StatusCode != HttpStatusCode.Conflict)
        {
            resp.EnsureSuccessStatusCode();
        }
    }

    private async Task CreateStoresCollectionAsync(CancellationToken cancellationToken)
    {
        var schema = new
        {
            name = StoresCollection,
            fields = new object[]
            {
                new { name = "slug", type = "string", index = false },
                new { name = "trade_name", type = "string" },
                new { name = "city", type = "string", facet = true },
                new { name = "state", type = "string", facet = true },
                new { name = "district", type = "string", facet = true, optional = true },
                new { name = "location", type = "geopoint", optional = true },
                new { name = "delivers_today", type = "bool", facet = true },
                new { name = "has_retail_products", type = "bool", facet = true },
                new { name = "rating_average", type = "float", sort = true },
                new { name = "review_count", type = "int32", sort = true },
                new { name = "logo_thumb_url", type = "string", optional = true, index = false },
                new { name = "updated_at", type = "int64", sort = true },
            },
        };
        using var resp = await Client().PostAsJsonAsync("collections", schema, cancellationToken);
        if (resp.StatusCode != HttpStatusCode.Conflict)
        {
            resp.EnsureSuccessStatusCode();
        }
    }

    private async Task CreateListingsCollectionAsync(CancellationToken cancellationToken)
    {
        var schema = new
        {
            name = ListingsCollection,
            fields = new object[]
            {
                new { name = "slug", type = "string", index = false },
                new { name = "title", type = "string" },
                new { name = "description", type = "string" },
                new { name = "category_id", type = "string", facet = true },
                new { name = "category_name", type = "string", facet = true },
                new { name = "price_cents", type = "int64", optional = true, facet = true, sort = true },
                new { name = "previous_price_cents", type = "int64", optional = true, index = false },
                new { name = "condition", type = "string", facet = true },
                new { name = "accepts_trade", type = "bool", facet = true },
                new { name = "city", type = "string", facet = true },
                new { name = "state", type = "string", facet = true },
                new { name = "district", type = "string", facet = true },
                new { name = "location", type = "geopoint", optional = true },
                new { name = "attribute_pairs", type = "string[]", facet = true, optional = true },
                new { name = "cover_thumb_url", type = "string", optional = true, index = false },
                new { name = "published_at", type = "int64", sort = true },
                new { name = "boost_rank", type = "int32", sort = true },
                new { name = "is_highlighted", type = "bool", facet = true },
            },
        };
        using var resp = await Client().PostAsJsonAsync("collections", schema, cancellationToken);
        if (resp.StatusCode != HttpStatusCode.Conflict)
        {
            resp.EnsureSuccessStatusCode();
        }
    }

    private async Task ImportJsonlAsync<T>(string collection, IEnumerable<T> docs, CancellationToken cancellationToken)
    {
        var sb = new StringBuilder();
        foreach (var doc in docs)
        {
            sb.AppendLine(JsonSerializer.Serialize(doc, JsonOptions));
        }

        using var content = new StringContent(sb.ToString(), Encoding.UTF8, "text/plain");
        using var resp = await Client().PostAsync($"collections/{collection}/documents/import?action=upsert", content, cancellationToken);
        resp.EnsureSuccessStatusCode();
    }

    private static string ToQueryString(Dictionary<string, string> values) =>
        string.Join("&", values.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));

    private static TsProductDoc ToWire(ProductSearchDocument d) => new()
    {
        Id = d.Id.ToString("D"),
        SellerId = d.SellerId.ToString("D"),
        SellerSlug = d.SellerSlug,
        SellerName = d.SellerName,
        City = d.City,
        State = d.State,
        District = d.District,
        Location = d.Latitude is { } lat && d.Longitude is { } lng ? [lat, lng] : null,
        CategoryId = d.CategoryId.ToString("D"),
        CategoryName = d.CategoryName,
        Name = d.Name,
        Description = d.Description,
        Brand = d.Brand,
        PriceCents = d.PriceCents,
        OriginalPriceCents = d.OriginalPriceCents,
        HasPromo = d.HasPromo,
        InStock = d.InStock,
        DeliversToday = d.DeliversToday,
        RatingAverage = d.RatingAverage,
        ThumbUrl = d.ThumbUrl,
        UpdatedAt = d.UpdatedAtUnix,
    };

    private static ProductSearchDocument FromWire(TsProductDoc d) => new(
        Guid.Parse(d.Id),
        Guid.Parse(d.SellerId),
        d.SellerSlug,
        d.SellerName,
        d.City,
        d.State,
        d.District,
        d.Location is { Length: 2 } ? d.Location[0] : null,
        d.Location is { Length: 2 } ? d.Location[1] : null,
        Guid.Parse(d.CategoryId),
        d.CategoryName,
        d.Name,
        d.Description,
        d.Brand,
        d.PriceCents,
        d.OriginalPriceCents,
        d.HasPromo,
        d.InStock,
        d.DeliversToday,
        d.RatingAverage,
        d.ThumbUrl,
        d.UpdatedAt);

    private static TsStoreDoc ToWire(StoreSearchDocument d) => new()
    {
        Id = d.Id.ToString("D"),
        Slug = d.Slug,
        TradeName = d.TradeName,
        City = d.City,
        State = d.State,
        District = d.District,
        Location = d.Latitude is { } lat && d.Longitude is { } lng ? [lat, lng] : null,
        DeliversToday = d.DeliversToday,
        HasRetailProducts = d.HasRetailProducts,
        RatingAverage = d.RatingAverage,
        ReviewCount = d.ReviewCount,
        LogoThumbUrl = d.LogoThumbUrl,
        UpdatedAt = d.UpdatedAtUnix,
    };

    private static StoreSearchDocument FromWire(TsStoreDoc d) => new(
        Guid.Parse(d.Id),
        d.Slug,
        d.TradeName,
        d.City,
        d.State,
        d.District,
        d.Location is { Length: 2 } ? d.Location[0] : null,
        d.Location is { Length: 2 } ? d.Location[1] : null,
        d.DeliversToday,
        d.HasRetailProducts,
        d.RatingAverage,
        d.ReviewCount,
        d.LogoThumbUrl,
        d.UpdatedAt);

    private static ProductSearchFacets ParseProductFacets(List<TsFacetCount>? facets)
    {
        var list = facets ?? [];
        var categories = Buckets(list, "category_name");
        var brands = Buckets(list, "brand");
        var inStock = BoolTrueCount(list, "in_stock");
        var deliversToday = BoolTrueCount(list, "delivers_today");
        var priceFacet = list.FirstOrDefault(f => f.FieldName == "price_cents");
        PriceRangeFacet? range = priceFacet?.Stats is { Min: { } min, Max: { } max }
            ? new PriceRangeFacet((long)Math.Round(min), (long)Math.Round(max))
            : null;
        return new ProductSearchFacets(categories, brands, inStock, deliversToday, range);
    }

    private static StoreSearchFacets ParseStoreFacets(List<TsFacetCount>? facets)
    {
        var list = facets ?? [];
        return new StoreSearchFacets(
            Buckets(list, "district"),
            BoolTrueCount(list, "delivers_today"),
            BoolTrueCount(list, "has_retail_products"));
    }

    private static ListingSearchFacets ParseListingFacets(List<TsFacetCount>? facets)
    {
        var list = facets ?? [];
        var priceFacet = list.FirstOrDefault(f => f.FieldName == "price_cents");
        PriceRangeFacet? range = priceFacet?.Stats is { Min: { } min, Max: { } max }
            ? new PriceRangeFacet((long)Math.Round(min), (long)Math.Round(max))
            : null;
        return new ListingSearchFacets(
            Buckets(list, "category_name"),
            Buckets(list, "condition"),
            Buckets(list, "attribute_pairs"),
            range);
    }

    private static TsListingDoc ToWire(ListingSearchDocument d) => new()
    {
        Id = d.Id.ToString("D"),
        Slug = d.Slug,
        Title = d.Title,
        Description = d.Description,
        CategoryId = d.CategoryId.ToString("D"),
        CategoryName = d.CategoryName,
        PriceCents = d.PriceCents,
        PreviousPriceCents = d.PreviousPriceCents,
        Condition = d.Condition,
        AcceptsTrade = d.AcceptsTrade,
        City = d.City,
        State = d.State,
        District = d.District,
        Location = d.Latitude is { } lat && d.Longitude is { } lng ? [lat, lng] : null,
        AttributePairs = d.AttributePairs.Count > 0 ? d.AttributePairs.ToArray() : [],
        CoverThumbUrl = d.CoverThumbUrl,
        PublishedAt = d.PublishedAtUnix,
        BoostRank = d.BoostRank,
        IsHighlighted = d.IsHighlighted,
    };

    private static ListingSearchDocument FromWire(TsListingDoc d) => new(
        Guid.Parse(d.Id),
        d.Slug,
        d.Title,
        d.Description,
        Guid.Parse(d.CategoryId),
        d.CategoryName,
        d.PriceCents,
        d.PreviousPriceCents,
        d.Condition,
        d.AcceptsTrade,
        d.City,
        d.State,
        d.District,
        d.Location is { Length: 2 } ? d.Location[0] : null,
        d.Location is { Length: 2 } ? d.Location[1] : null,
        d.AttributePairs ?? [],
        d.CoverThumbUrl,
        d.PublishedAt,
        d.BoostRank,
        d.IsHighlighted);

    private static List<FacetBucket> Buckets(List<TsFacetCount> facets, string field) =>
        facets.FirstOrDefault(f => f.FieldName == field)?.Counts?
            .Where(c => !string.IsNullOrWhiteSpace(c.Value))
            .Select(c => new FacetBucket(c.Value!, c.Count))
            .ToList() ?? [];

    private static int BoolTrueCount(List<TsFacetCount> facets, string field) =>
        facets.FirstOrDefault(f => f.FieldName == field)?.Counts?
            .FirstOrDefault(c => string.Equals(c.Value, "true", StringComparison.OrdinalIgnoreCase))?.Count ?? 0;

    private sealed class TsProductDoc
    {
        public string Id { get; set; } = string.Empty;
        public string SellerId { get; set; } = string.Empty;
        public string SellerSlug { get; set; } = string.Empty;
        public string SellerName { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public string? District { get; set; }
        public double[]? Location { get; set; }
        public string CategoryId { get; set; } = string.Empty;
        public string CategoryName { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string? Brand { get; set; }
        public long PriceCents { get; set; }
        public long OriginalPriceCents { get; set; }
        public bool HasPromo { get; set; }
        public bool InStock { get; set; }
        public bool DeliversToday { get; set; }
        public double RatingAverage { get; set; }
        public string? ThumbUrl { get; set; }
        public long UpdatedAt { get; set; }
    }

    private sealed class TsStoreDoc
    {
        public string Id { get; set; } = string.Empty;
        public string Slug { get; set; } = string.Empty;
        public string TradeName { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public string? District { get; set; }
        public double[]? Location { get; set; }
        public bool DeliversToday { get; set; }
        public bool HasRetailProducts { get; set; }
        public double RatingAverage { get; set; }
        public int ReviewCount { get; set; }
        public string? LogoThumbUrl { get; set; }
        public long UpdatedAt { get; set; }
    }

    private sealed class TsListingDoc
    {
        public string Id { get; set; } = string.Empty;
        public string Slug { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string CategoryId { get; set; } = string.Empty;
        public string CategoryName { get; set; } = string.Empty;
        public long? PriceCents { get; set; }
        public long? PreviousPriceCents { get; set; }
        public string Condition { get; set; } = string.Empty;
        public bool AcceptsTrade { get; set; }
        public string City { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public string District { get; set; } = string.Empty;
        public double[]? Location { get; set; }
        public string[]? AttributePairs { get; set; }
        public string? CoverThumbUrl { get; set; }
        public long PublishedAt { get; set; }
        public int BoostRank { get; set; }
        public bool IsHighlighted { get; set; }
    }

    private sealed class TsSearchResponse<T>
    {
        public int Found { get; set; }
        public List<TsHit<T>>? Hits { get; set; }
        public List<TsFacetCount>? FacetCounts { get; set; }
    }

    private sealed class TsHit<T>
    {
        public T? Document { get; set; }
    }

    private sealed class TsFacetCount
    {
        public string FieldName { get; set; } = string.Empty;
        public List<TsFacetValue>? Counts { get; set; }
        public TsFacetStats? Stats { get; set; }
    }

    private sealed class TsFacetValue
    {
        public string? Value { get; set; }
        public int Count { get; set; }
    }

    private sealed class TsFacetStats
    {
        public double? Min { get; set; }
        public double? Max { get; set; }
    }
}
