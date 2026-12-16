using Mawi.Market.SharedKernel.Events;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Catalog.Contracts;

public static class CatalogModuleInfo
{
    public const string Code = "catalog";
    public const string Schema = "catalog";

    /// <summary>
    /// Fuso das cidades do piloto para horários de item (RN-CAT-04). Todas no horário de Brasília;
    /// quando houver cidade em outro fuso, o fuso passa a ser dado da cidade (SPEC-GEO-001).
    /// </summary>
    public const string PilotTimeZone = "America/Sao_Paulo";
}

/// <summary>Linha a precificar: item de cardápio (tamanho/complementos/meio a meio) ou produto de varejo (VariantId + Quantity).</summary>
public sealed record PriceLineRequest(Guid ItemId, Guid? SizeId, IReadOnlyList<Guid> OptionIds, Guid? SecondFlavorId, Guid? VariantId = null, int Quantity = 1);

public sealed record PricedOption(Guid Id, string Name, long PriceCents);

/// <summary>Cópia do que foi comprado (RN-CAT-06) com o preço unitário calculado no servidor (RN-DLV-05).</summary>
public sealed record PricedLine(
    Guid ItemId,
    Guid SellerId,
    Guid CategoryId,
    string Name,
    string? SizeName,
    string? SecondFlavorName,
    IReadOnlyList<PricedOption> Options,
    long UnitPriceCents,
    IReadOnlyDictionary<string, string> Attributes,
    int? MinimumAge,
    Guid? VariantId = null);

/// <summary>Preço e disponibilidade para o carrinho e o checkout (SPEC-ORD-001, RN-ORD-02, SPEC-CAT-002).</summary>
public interface IMenuPricing
{
    /// <summary>
    /// Recalcula cada linha com <c>PriceCalculator</c> (cardápio) ou preço vigente e estoque disponível da variação (varejo).
    /// Falha com o erro do catálogo (ex.: <c>catalog.flavors_invalid</c>, <c>catalog.item_unavailable</c>, <c>catalog.out_of_stock</c>).
    /// </summary>
    Task<Result<IReadOnlyList<PricedLine>>> PriceAsync(IReadOnlyList<PriceLineRequest> lines, bool storeOpen, CancellationToken cancellationToken);
}

/// <summary>Linha de estoque de variação a reservar no checkout (SPEC-CAT-002 RN-CAT2-06).</summary>
public sealed record StockReservationLine(Guid VariantId, int Quantity);

/// <summary>Controle atômico de reservas de estoque de varejo no banco (SPEC-CAT-002 RN-CAT2-06).</summary>
public interface IInventoryService
{
    /// <summary>Reserva atomicamente todas as variações do pedido; rollback completo com <c>catalog.out_of_stock</c> se faltar saldo.</summary>
    Task<Result> ReserveAsync(Guid orderId, Guid sellerId, IReadOnlyList<StockReservationLine> lines, DateTimeOffset expiresAt, CancellationToken cancellationToken);

    /// <summary>Confirma a baixa definitiva (pagamento aprovado ou pedido na entrega). Idempotente por pedido.</summary>
    Task CommitAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>Libera ou repõe o estoque do pedido cancelado, recusado ou expirado. Idempotente por pedido.</summary>
    Task ReleaseAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>Repõe unidades ao estoque físico após recebimento de devolução (SPEC-MKT-002).</summary>
    Task RestockAsync(Guid sellerId, IReadOnlyList<StockReservationLine> lines, CancellationToken cancellationToken);
}

/// <summary>Variação esgotada voltou a ter estoque: notifica quem pediu "avise-me" (RN-MKT-01 / RN-CAT2-03).</summary>
public sealed record ProductBackInStockIntegrationEvent(
    Guid StoreId,
    Guid ProductId,
    Guid VariantId,
    string ProductName,
    string VariantName,
    IReadOnlyList<Guid> AccountIds) : IntegrationEvent(StoreId);

/// <summary>Produto de varejo publicado, alterado, sem estoque ou despublicado (SPEC-SRC-001).</summary>
public sealed record ProductSearchChangedIntegrationEvent(Guid ProductId, Guid StoreId, bool Deleted) : IntegrationEvent(StoreId);

/// <summary>Snapshot somente-leitura de produto publicado para indexação no módulo search.</summary>
public sealed record ProductSearchSnapshot(
    Guid ProductId,
    Guid SellerId,
    Guid CategoryId,
    string Name,
    string? Description,
    string? Brand,
    long PriceCents,
    long OriginalPriceCents,
    bool HasPromo,
    bool InStock,
    string? ThumbUrl,
    DateTimeOffset UpdatedAt);

public interface ICatalogSearchSource
{
    Task<ProductSearchSnapshot?> GetPublishedProductAsync(Guid productId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ProductSearchSnapshot>> ListPublishedProductsAsync(CancellationToken cancellationToken);
}
