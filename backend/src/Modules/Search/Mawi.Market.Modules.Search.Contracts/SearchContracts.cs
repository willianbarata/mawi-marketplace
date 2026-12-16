namespace Mawi.Market.Modules.Search.Contracts;

public static class SearchModuleInfo
{
    public const string Code = "search";
}

public static class SearchPermissions
{
    /// <summary>Operador MAWI autorizado a disparar reindexação completa do índice de busca (SPEC-SRC-001).</summary>
    public const string Reindex = "search.reindex";
}

public sealed record SearchReindexSummary(int ProductsIndexed, int StoresIndexed, long DurationMs, int ListingsIndexed = 0);

/// <summary>Reconstrução completa do índice de busca a partir do PostgreSQL (CLI reindex-search e DemoData).</summary>
public interface ISearchReindexer
{
    Task<SearchReindexSummary> ReindexAllAsync(CancellationToken cancellationToken);
}
