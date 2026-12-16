using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Search.Domain;

public static class SearchErrors
{
    public static readonly Error EngineUnavailable = Error.Failure("search.engine_unavailable", "O serviço de busca está temporariamente indisponível.");
    public static readonly Error InvalidCoordinates = Error.Validation("search.invalid_coordinates", "Informe latitude e longitude válidas junto com o raio de busca.");
    public static readonly Error InvalidPriceRange = Error.Validation("search.invalid_price_range", "O preço mínimo não pode ser maior que o preço máximo.");
    public static readonly Error InvalidSort = Error.Validation("search.invalid_sort", "Ordenação inválida.");
}

public static class ProductSortModes
{
    public const string Relevance = "relevance";
    public const string PriceAsc = "price_asc";
    public const string PriceDesc = "price_desc";
    public const string Distance = "distance";
    public const string Rating = "rating";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Relevance, PriceAsc, PriceDesc, Distance, Rating,
    };
}

public static class StoreSortModes
{
    public const string Relevance = "relevance";
    public const string Distance = "distance";
    public const string Rating = "rating";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Relevance, Distance, Rating,
    };
}

public static class ListingSortModes
{
    public const string Relevance = "relevance";
    public const string Recent = "recent";
    public const string PriceAsc = "price_asc";
    public const string Nearest = "nearest";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Relevance, Recent, PriceAsc, Nearest,
    };
}

/// <summary>Documento indexado de produto de varejo (SPEC-SRC-001).</summary>
public sealed record ProductSearchDocument(
    Guid Id,
    Guid SellerId,
    string SellerSlug,
    string SellerName,
    string City,
    string State,
    string? District,
    double? Latitude,
    double? Longitude,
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
    long UpdatedAtUnix);

/// <summary>Documento indexado de loja aprovada (SPEC-SRC-001).</summary>
public sealed record StoreSearchDocument(
    Guid Id,
    string Slug,
    string TradeName,
    string City,
    string State,
    string? District,
    double? Latitude,
    double? Longitude,
    bool DeliversToday,
    bool HasRetailProducts,
    double RatingAverage,
    int ReviewCount,
    string? LogoThumbUrl,
    long UpdatedAtUnix);

public sealed record ProductSearchCriteria(
    string Query,
    string? Category,
    string? Brand,
    long? MinPriceCents,
    long? MaxPriceCents,
    bool InStockOnly,
    bool? DeliversToday,
    double? Latitude,
    double? Longitude,
    double? RadiusKm,
    string Sort,
    int Page,
    int PageSize)
{
    public const int MaxPageSize = 50;

    public static Result<ProductSearchCriteria> Create(
        string? query,
        string? category,
        string? brand,
        long? minPriceCents,
        long? maxPriceCents,
        bool inStockOnly,
        bool? deliversToday,
        double? latitude,
        double? longitude,
        double? radiusKm,
        string? sort,
        int page,
        int pageSize)
    {
        if ((latitude.HasValue != longitude.HasValue)
            || (latitude is < -90 or > 90)
            || (longitude is < -180 or > 180)
            || (radiusKm is <= 0 or > 200)
            || (radiusKm.HasValue && !latitude.HasValue))
        {
            return SearchErrors.InvalidCoordinates;
        }

        if (minPriceCents < 0 || maxPriceCents < 0 || (minPriceCents.HasValue && maxPriceCents.HasValue && minPriceCents > maxPriceCents))
        {
            return SearchErrors.InvalidPriceRange;
        }

        var normalizedSort = string.IsNullOrWhiteSpace(sort) ? ProductSortModes.Relevance : sort.Trim().ToLowerInvariant();
        if (!ProductSortModes.All.Contains(normalizedSort))
        {
            return SearchErrors.InvalidSort;
        }

        if (normalizedSort == ProductSortModes.Distance && !latitude.HasValue)
        {
            return SearchErrors.InvalidCoordinates;
        }

        return new ProductSearchCriteria(
            NormalizeQuery(query),
            Clean(category),
            Clean(brand),
            minPriceCents,
            maxPriceCents,
            inStockOnly,
            deliversToday,
            latitude,
            longitude,
            radiusKm,
            normalizedSort,
            Math.Max(1, page),
            Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, MaxPageSize));
    }

    public static string NormalizeQuery(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "*" : value.Trim();

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record StoreSearchCriteria(
    string Query,
    string? District,
    bool? DeliversToday,
    bool? HasRetailProducts,
    double? Latitude,
    double? Longitude,
    double? RadiusKm,
    string Sort,
    int Page,
    int PageSize)
{
    public const int MaxPageSize = 50;

    public static Result<StoreSearchCriteria> Create(
        string? query,
        string? district,
        bool? deliversToday,
        bool? hasRetailProducts,
        double? latitude,
        double? longitude,
        double? radiusKm,
        string? sort,
        int page,
        int pageSize)
    {
        if ((latitude.HasValue != longitude.HasValue)
            || (latitude is < -90 or > 90)
            || (longitude is < -180 or > 180)
            || (radiusKm is <= 0 or > 200)
            || (radiusKm.HasValue && !latitude.HasValue))
        {
            return SearchErrors.InvalidCoordinates;
        }

        var normalizedSort = string.IsNullOrWhiteSpace(sort) ? StoreSortModes.Relevance : sort.Trim().ToLowerInvariant();
        if (!StoreSortModes.All.Contains(normalizedSort))
        {
            return SearchErrors.InvalidSort;
        }

        if (normalizedSort == StoreSortModes.Distance && !latitude.HasValue)
        {
            return SearchErrors.InvalidCoordinates;
        }

        return new StoreSearchCriteria(
            ProductSearchCriteria.NormalizeQuery(query),
            string.IsNullOrWhiteSpace(district) ? null : district.Trim(),
            deliversToday,
            hasRetailProducts,
            latitude,
            longitude,
            radiusKm,
            normalizedSort,
            Math.Max(1, page),
            Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, MaxPageSize));
    }
}

public sealed record FacetBucket(string Value, int Count);

public sealed record PriceRangeFacet(long MinCents, long MaxCents);

public sealed record ProductSearchFacets(
    IReadOnlyList<FacetBucket> Categories,
    IReadOnlyList<FacetBucket> Brands,
    int InStockCount,
    int DeliversTodayCount,
    PriceRangeFacet? PriceRange);

public sealed record StoreSearchFacets(
    IReadOnlyList<FacetBucket> Districts,
    int DeliversTodayCount,
    int HasRetailProductsCount);

public sealed record SearchHit<T>(T Document, double? DistanceKm);

public sealed record ProductSearchPage(int Total, int Page, int PageSize, IReadOnlyList<SearchHit<ProductSearchDocument>> Hits, ProductSearchFacets Facets);

public sealed record StoreSearchPage(int Total, int Page, int PageSize, IReadOnlyList<SearchHit<StoreSearchDocument>> Hits, StoreSearchFacets Facets);

/// <summary>Documento indexado de anúncio do Desapega (SPEC-CLS-002).</summary>
public sealed record ListingSearchDocument(
    Guid Id,
    string Slug,
    string Title,
    string Description,
    Guid CategoryId,
    string CategoryName,
    long? PriceCents,
    long? PreviousPriceCents,
    string Condition,
    bool AcceptsTrade,
    string City,
    string State,
    string District,
    double? Latitude,
    double? Longitude,
    IReadOnlyList<string> AttributePairs,
    string? CoverThumbUrl,
    long PublishedAtUnix,
    int BoostRank,
    bool IsHighlighted);

public sealed record ListingSearchCriteria(
    string Query,
    Guid? CategoryId,
    string? City,
    string? State,
    string? Condition,
    bool? AcceptsTrade,
    long? MinPriceCents,
    long? MaxPriceCents,
    IReadOnlyList<string> AttributePairs,
    double? Latitude,
    double? Longitude,
    double? RadiusKm,
    string Sort,
    int Page,
    int PageSize)
{
    public const int MaxPageSize = 50;

    public static Result<ListingSearchCriteria> Create(
        string? query,
        Guid? categoryId,
        string? city,
        string? state,
        string? condition,
        bool? acceptsTrade,
        long? minPriceCents,
        long? maxPriceCents,
        IReadOnlyList<string>? rawAttributes,
        double? latitude,
        double? longitude,
        double? radiusKm,
        string? sort,
        int page,
        int pageSize)
    {
        if ((latitude.HasValue != longitude.HasValue)
            || (latitude is < -90 or > 90)
            || (longitude is < -180 or > 180)
            || (radiusKm is <= 0 or > 200)
            || (radiusKm.HasValue && !latitude.HasValue))
        {
            return SearchErrors.InvalidCoordinates;
        }

        if (minPriceCents < 0 || maxPriceCents < 0 || (minPriceCents.HasValue && maxPriceCents.HasValue && minPriceCents > maxPriceCents))
        {
            return SearchErrors.InvalidPriceRange;
        }

        var normalizedSort = string.IsNullOrWhiteSpace(sort) ? ListingSortModes.Relevance : sort.Trim().ToLowerInvariant();
        if (!ListingSortModes.All.Contains(normalizedSort))
        {
            return SearchErrors.InvalidSort;
        }

        if (normalizedSort == ListingSortModes.Nearest && !latitude.HasValue)
        {
            return SearchErrors.InvalidCoordinates;
        }

        var pairs = NormalizeAttributePairs(rawAttributes);

        return new ListingSearchCriteria(
            ProductSearchCriteria.NormalizeQuery(query),
            categoryId,
            Clean(city),
            string.IsNullOrWhiteSpace(state) ? null : state.Trim().ToUpperInvariant(),
            string.IsNullOrWhiteSpace(condition) ? null : condition.Trim().ToLowerInvariant(),
            acceptsTrade,
            minPriceCents,
            maxPriceCents,
            pairs,
            latitude,
            longitude,
            radiusKm,
            normalizedSort,
            Math.Max(1, page),
            Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, MaxPageSize));
    }

    public static IReadOnlyList<string> NormalizeAttributePairs(IReadOnlyList<string>? raw)
    {
        if (raw is null || raw.Count == 0)
        {
            return [];
        }

        var result = new List<string>(raw.Count);
        foreach (var entry in raw)
        {
            if (string.IsNullOrWhiteSpace(entry))
            {
                continue;
            }

            var sepIndex = entry.IndexOf(':');
            if (sepIndex < 0)
            {
                sepIndex = entry.IndexOf('=');
            }

            if (sepIndex <= 0 || sepIndex >= entry.Length - 1)
            {
                continue;
            }

            var key = entry[..sepIndex].Trim().ToLowerInvariant();
            var value = entry[(sepIndex + 1)..].Trim();
            if (key.Length > 0 && value.Length > 0)
            {
                result.Add($"{key}={value}");
            }
        }

        return result;
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record ListingSearchFacets(
    IReadOnlyList<FacetBucket> Categories,
    IReadOnlyList<FacetBucket> Conditions,
    IReadOnlyList<FacetBucket> Attributes,
    PriceRangeFacet? PriceRange);

public sealed record ListingSearchPage(
    int Total,
    int Page,
    int PageSize,
    IReadOnlyList<SearchHit<ListingSearchDocument>> Hits,
    ListingSearchFacets Facets);

/// <summary>Cálculo de distância em km via fórmula de Haversine (RN-GEO-02, arredondada para 0,1 km).</summary>
public static class GeoDistance
{
    private const double EarthRadiusKm = 6371.0;

    public static double? BetweenKm(double? lat1, double? lng1, double? lat2, double? lng2)
    {
        if (lat1 is not { } a1 || lng1 is not { } o1 || lat2 is not { } a2 || lng2 is not { } o2)
        {
            return null;
        }

        var dLat = ToRad(a2 - a1);
        var dLng = ToRad(o2 - o1);
        var sinLat = Math.Sin(dLat / 2);
        var sinLng = Math.Sin(dLng / 2);
        var h = (sinLat * sinLat) + (Math.Cos(ToRad(a1)) * Math.Cos(ToRad(a2)) * sinLng * sinLng);
        var c = 2 * Math.Atan2(Math.Sqrt(h), Math.Sqrt(Math.Max(0, 1 - h)));
        return Math.Round(EarthRadiusKm * c, 1);
    }

    private static double ToRad(double deg) => deg * (Math.PI / 180.0);
}
