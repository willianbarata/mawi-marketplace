namespace Mawi.Market.Application.Pagination;

/// <summary>Paginação por página (backoffice).</summary>
public sealed record PageRequest(int Page = 1, int PageSize = 25)
{
    public const int MaxPageSize = 200;

    public int SafePage => Page < 1 ? 1 : Page;

    public int SafePageSize => PageSize switch
    {
        < 1 => 25,
        > MaxPageSize => MaxPageSize,
        _ => PageSize,
    };

    public int Skip => (SafePage - 1) * SafePageSize;
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, long TotalCount)
{
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);

    public bool HasNextPage => Page < TotalPages;
}

/// <summary>Paginação por cursor (listas grandes e sincronização).</summary>
public sealed record CursorRequest(string? Cursor = null, int Limit = 50)
{
    public int SafeLimit => Limit switch
    {
        < 1 => 50,
        > 500 => 500,
        _ => Limit,
    };
}

public sealed record CursorResult<T>(IReadOnlyList<T> Items, string? NextCursor);
