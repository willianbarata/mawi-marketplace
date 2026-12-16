namespace Mawi.Market.Modules.Partners.Contracts;

public static class PartnersModuleInfo
{
    public const string Code = "partners";
    public const string Schema = "partners";
}

public static class PartnersPermissions
{
    /// <summary>Operador MAWI que cadastra, suspende e rotaciona aplicações parceiras no Backoffice.</summary>
    public const string Manage = "partners.manage";
}

/// <summary>Escopos oficiais da API de Parceiros (docs/12 §2, SPEC-PRT-001).</summary>
public static class PartnerScopeNames
{
    public const string CatalogRead = "catalog:read";
    public const string CatalogWrite = "catalog:write";
    public const string StockWrite = "stock:write";
    public const string OrdersRead = "orders:read";
    public const string OrdersWrite = "orders:write";
    public const string StoreWrite = "store:write";
    public const string FinanceRead = "finance:read";

    public static readonly IReadOnlyList<string> All =
    [
        CatalogRead,
        CatalogWrite,
        StockWrite,
        OrdersRead,
        OrdersWrite,
        StoreWrite,
        FinanceRead,
    ];

    public static bool IsValid(string scope) =>
        All.Contains(scope, StringComparer.Ordinal);
}

/// <summary>Aplicação integradora que controla o catálogo da loja (RN-INT-01).</summary>
public sealed record ActivePartnerManager(Guid ApplicationId, string ApplicationName, Guid ConnectionId);

/// <summary>
/// Consultas leves usadas por <c>catalog</c> (RN-INT-01) e <c>ordering</c> (RN-INT-02)
/// para respeitar integrações ativas sem acoplamento interno.
/// </summary>
public interface IPartnerIntegrationGuard
{
    /// <summary>Retorna a aplicação ativa que detém <c>catalog:write</c> (ou <c>stock:write</c> quando <paramref name="forStock"/> = true) na loja.</summary>
    Task<ActivePartnerManager?> GetActiveCatalogManagerAsync(Guid sellerId, bool forStock, CancellationToken cancellationToken);

    /// <summary>Indica se a loja tem integração ativa com <c>orders:write</c> e quais pedidos tiveram falha na entrega do webhook <c>order.created</c>.</summary>
    Task<PartnerOrderFallbackInfo> GetOrderFallbackInfoAsync(Guid sellerId, IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken);
}

public sealed record PartnerOrderFallbackInfo(bool HasOrdersIntegration, IReadOnlySet<Guid> FailedWebhookOrderIds);
