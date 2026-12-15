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

/// <summary>Linha a precificar: item, tamanho, complementos e o segundo sabor (meio a meio).</summary>
public sealed record PriceLineRequest(Guid ItemId, Guid? SizeId, IReadOnlyList<Guid> OptionIds, Guid? SecondFlavorId);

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
    int? MinimumAge);

/// <summary>Preço e disponibilidade para o carrinho e o checkout (SPEC-ORD-001, RN-ORD-02).</summary>
public interface IMenuPricing
{
    /// <summary>
    /// Recalcula cada linha com <c>PriceCalculator</c>. Falha com o erro do catálogo (ex.: <c>catalog.flavors_invalid</c>,
    /// <c>catalog.item_unavailable</c>) na primeira linha inválida. <paramref name="storeOpen"/> = loja aberta agora.
    /// </summary>
    Task<Mawi.Market.SharedKernel.Results.Result<IReadOnlyList<PricedLine>>> PriceAsync(IReadOnlyList<PriceLineRequest> lines, bool storeOpen, CancellationToken cancellationToken);
}
