using System.Globalization;
using System.Text;
using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Catalog.Domain;

/// <summary>Rascunho editável de uma variação de produto de varejo (SPEC-CAT-002).</summary>
public sealed record VariantDraft(
    Guid? Id,
    string Sku,
    string Name,
    IReadOnlyDictionary<string, string>? Options,
    string? Barcode,
    long PriceCents,
    long? PromoPriceCents,
    DateTimeOffset? PromoStartsAt,
    DateTimeOffset? PromoEndsAt,
    int StockOnHand,
    bool Active = true);

/// <summary>Rascunho editável de um produto de varejo (SPEC-CAT-002).</summary>
public sealed record ProductDraft(
    Guid CategoryId,
    string Name,
    string? Description,
    string? Brand,
    int WeightGrams,
    int WidthCm,
    int HeightCm,
    int LengthCm,
    IReadOnlyDictionary<string, string>? Attributes,
    IReadOnlyList<VariantDraft> Variants);

/// <summary>Histórico append-only de preços regulares da variação (RN-MKT-02 / RN-CAT2-04).</summary>
public sealed class VariantPriceHistory : Entity<Guid>, IOwnedBySeller
{
    private VariantPriceHistory()
    {
    }

    private VariantPriceHistory(Guid id, Guid sellerId, Guid variantId, long priceCents, DateTimeOffset recordedAt)
        : base(id)
    {
        SellerId = sellerId;
        VariantId = variantId;
        PriceCents = priceCents;
        RecordedAt = recordedAt;
    }

    public Guid SellerId { get; private set; }

    public Guid VariantId { get; private set; }

    public long PriceCents { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    public static VariantPriceHistory Record(Guid sellerId, Guid variantId, long priceCents, DateTimeOffset now) =>
        new(Ids.New(), sellerId, variantId, priceCents, now);
}

public enum StockReservationStatus
{
    Reserved = 0,
    Committed = 1,
    Released = 2,
    Restocked = 3,
}

/// <summary>Reserva de estoque vinculada a um pedido (RN-CAT2-06). Garante idempotência na confirmação/liberação.</summary>
public sealed class StockReservation : Entity<Guid>, IOwnedBySeller
{
    private StockReservation()
    {
    }

    public StockReservation(Guid sellerId, Guid orderId, Guid variantId, int quantity, DateTimeOffset expiresAt, DateTimeOffset now)
        : base(Ids.New())
    {
        SellerId = sellerId;
        OrderId = orderId;
        VariantId = variantId;
        Quantity = quantity;
        Status = StockReservationStatus.Reserved;
        ExpiresAt = expiresAt;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid SellerId { get; private set; }

    public Guid OrderId { get; private set; }

    public Guid VariantId { get; private set; }

    public int Quantity { get; private set; }

    public StockReservationStatus Status { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }
}

/// <summary>Alerta "avise-me" para variação esgotada (RN-MKT-01 / RN-CAT2-03).</summary>
public sealed class StockAlert : Entity<Guid>, IOwnedBySeller
{
    private StockAlert()
    {
    }

    public StockAlert(Guid sellerId, Guid productId, Guid variantId, Guid accountId, DateTimeOffset now)
        : base(Ids.New())
    {
        SellerId = sellerId;
        ProductId = productId;
        VariantId = variantId;
        AccountId = accountId;
        CreatedAt = now;
    }

    public Guid SellerId { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid VariantId { get; private set; }

    public Guid AccountId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? NotifiedAt { get; private set; }

    public void MarkNotified(DateTimeOffset now) => NotifiedAt ??= now;
}

/// <summary>Variação vendável de um produto de varejo (SKU, cor/tamanho, EAN, preço, promoção e estoque).</summary>
public sealed class ProductVariant : Entity<Guid>, IOwnedBySeller
{
    public const int SkuMinLength = 2;
    public const int SkuMaxLength = 60;
    public const int NameMaxLength = 80;

    private ProductVariant()
    {
    }

    private ProductVariant(Guid id, Guid sellerId, Guid productId)
        : base(id)
    {
        SellerId = sellerId;
        ProductId = productId;
    }

    public Guid SellerId { get; private set; }

    public Guid ProductId { get; private set; }

    public string Sku { get; private set; } = string.Empty;

    /// <summary>SKU normalizado (MAIÚSCULO, sem espaços externos) para índice único por loja.</summary>
    public string NormalizedSku { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public Dictionary<string, string> Options { get; private set; } = [];

    /// <summary>EAN/GTIN opcional: 8, 12, 13 ou 14 dígitos numéricos.</summary>
    public string? Barcode { get; private set; }

    public long PriceCents { get; private set; }

    public long? PromoPriceCents { get; private set; }

    public DateTimeOffset? PromoStartsAt { get; private set; }

    public DateTimeOffset? PromoEndsAt { get; private set; }

    /// <summary>Estoque físico total da loja (sempre >= StockReserved).</summary>
    public int StockOnHand { get; private set; }

    /// <summary>Quantidade reservada em pedidos aguardando pagamento/confirmação.</summary>
    public int StockReserved { get; private set; }

    public bool Active { get; private set; }

    public int AvailableStock => Math.Max(0, StockOnHand - StockReserved);

    public static string NormalizeSku(string sku) => (sku ?? string.Empty).Trim().ToUpperInvariant();

    public static bool IsValidBarcode(string? barcode)
    {
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return true;
        }

        var trimmed = barcode.Trim();
        return trimmed.Length is 8 or 12 or 13 or 14 && trimmed.All(char.IsAsciiDigit);
    }

    public static Result<ProductVariant> Create(Guid sellerId, Guid productId, VariantDraft draft, DateTimeOffset now, long? minRegularPriceLast30Days = null)
    {
        var variant = new ProductVariant(draft.Id is { } id && id != Guid.Empty ? id : Ids.New(), sellerId, productId);
        var set = variant.Apply(draft, now, minRegularPriceLast30Days);
        return set.IsFailure ? set.Error : variant;
    }

    public Result Apply(VariantDraft draft, DateTimeOffset now, long? minRegularPriceLast30Days)
    {
        var sku = (draft.Sku ?? string.Empty).Trim();
        var name = (draft.Name ?? string.Empty).Trim();
        var barcode = string.IsNullOrWhiteSpace(draft.Barcode) ? null : draft.Barcode.Trim();

        if (sku.Length is < SkuMinLength or > SkuMaxLength
            || name.Length is < 1 or > NameMaxLength
            || !IsValidBarcode(barcode)
            || draft.PriceCents <= 0
            || draft.StockOnHand < 0)
        {
            return CatalogErrors.InvalidVariant;
        }

        if (draft.StockOnHand < StockReserved)
        {
            return CatalogErrors.StockBelowReserved;
        }

        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (draft.Options is not null)
        {
            foreach (var (k, v) in draft.Options)
            {
                var key = k?.Trim() ?? string.Empty;
                var val = v?.Trim() ?? string.Empty;
                if (key.Length is 0 or > 40 || val.Length is 0 or > 60)
                {
                    return CatalogErrors.InvalidVariant;
                }

                options[key] = val;
            }
        }

        var promoCheck = ValidatePromo(draft.PriceCents, draft.PromoPriceCents, draft.PromoStartsAt, draft.PromoEndsAt, minRegularPriceLast30Days, now);
        if (promoCheck.IsFailure)
        {
            return promoCheck.Error;
        }

        Sku = sku;
        NormalizedSku = NormalizeSku(sku);
        Name = name;
        Options = options;
        Barcode = barcode;
        PriceCents = draft.PriceCents;
        PromoPriceCents = draft.PromoPriceCents;
        PromoStartsAt = draft.PromoPriceCents.HasValue ? draft.PromoStartsAt : null;
        PromoEndsAt = draft.PromoPriceCents.HasValue ? draft.PromoEndsAt : null;
        StockOnHand = draft.StockOnHand;
        Active = draft.Active;
        return Result.Success();
    }

    /// <summary>RN-MKT-02 / RN-CAT2-04: promoção exige preço menor que o regular, vigência válida e sem elevar o preço "de" acima do menor praticado nos últimos 30 dias.</summary>
    public static Result ValidatePromo(
        long regularPriceCents,
        long? promoPriceCents,
        DateTimeOffset? promoStartsAt,
        DateTimeOffset? promoEndsAt,
        long? minRegularPriceLast30Days,
        DateTimeOffset now)
    {
        if (promoPriceCents is null)
        {
            return Result.Success();
        }

        if (promoPriceCents.Value <= 0 || promoPriceCents.Value >= regularPriceCents)
        {
            return CatalogErrors.PromoPriceInvalid;
        }

        if (promoStartsAt is null || promoEndsAt is null || promoEndsAt.Value <= promoStartsAt.Value || promoEndsAt.Value <= now)
        {
            return CatalogErrors.PromoPriceInvalid;
        }

        if (minRegularPriceLast30Days is { } min30 && regularPriceCents > min30)
        {
            return CatalogErrors.PromoPriceInvalid;
        }

        return Result.Success();
    }

    /// <summary>Retorna (preço efetivo cobrado agora, preço "de" riscado se em promoção vigente).</summary>
    public (long EffectivePriceCents, long? CompareAtPriceCents) EffectivePriceAt(DateTimeOffset utcNow)
    {
        if (PromoPriceCents is { } promo
            && PromoStartsAt is { } start
            && PromoEndsAt is { } end
            && utcNow >= start
            && utcNow <= end
            && promo > 0
            && promo < PriceCents)
        {
            return (promo, PriceCents);
        }

        return (PriceCents, null);
    }

    public Result SetStockOnHand(int newStockOnHand)
    {
        if (newStockOnHand < 0)
        {
            return CatalogErrors.InvalidVariant;
        }

        if (newStockOnHand < StockReserved)
        {
            return CatalogErrors.StockBelowReserved;
        }

        StockOnHand = newStockOnHand;
        return Result.Success();
    }
}

/// <summary>Produto físico de varejo (vertical Lojas, SPEC-CAT-002).</summary>
public sealed class Product : AggregateRoot<Guid>, IOwnedBySeller
{
    public const int NameMinLength = 2;
    public const int NameMaxLength = 120;
    public const int DescriptionMaxLength = 2000;
    public const int BrandMaxLength = 80;
    public const int MaxPhotos = 8;
    public const int MaxVariants = 50;

    private readonly List<ProductVariant> _variants = [];

    private Product()
    {
    }

    private Product(Guid id, Guid sellerId, DateTimeOffset now)
        : base(id)
    {
        SellerId = sellerId;
        Status = ItemStatus.Draft;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid SellerId { get; private set; }

    public Guid CategoryId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string Slug { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public string? Brand { get; private set; }

    public int WeightGrams { get; private set; }

    public int WidthCm { get; private set; }

    public int HeightCm { get; private set; }

    public int LengthCm { get; private set; }

    public Dictionary<string, string> Attributes { get; private set; } = [];

    public List<ItemPhoto> Photos { get; private set; } = [];

    public ItemStatus Status { get; private set; }

    public string? BlockReason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyList<ProductVariant> Variants => _variants;

    public bool IsListed => Status == ItemStatus.Active;

    public static Result<Product> Create(
        Guid sellerId,
        ProductDraft draft,
        DateTimeOffset now,
        Func<Guid, long?>? minRegularPriceLookup = null)
    {
        var product = new Product(Ids.New(), sellerId, now);
        var updated = product.Update(draft, now, minRegularPriceLookup);
        return updated.IsFailure ? updated.Error : product;
    }

    public Result Update(
        ProductDraft draft,
        DateTimeOffset now,
        Func<Guid, long?>? minRegularPriceLookup = null)
    {
        var name = (draft.Name ?? string.Empty).Trim();
        var description = string.IsNullOrWhiteSpace(draft.Description) ? null : draft.Description.Trim();
        var brand = string.IsNullOrWhiteSpace(draft.Brand) ? null : draft.Brand.Trim();
        var variants = draft.Variants ?? [];

        if (name.Length is < NameMinLength or > NameMaxLength
            || description?.Length > DescriptionMaxLength
            || brand?.Length > BrandMaxLength
            || draft.WeightGrams <= 0
            || draft.WidthCm <= 0
            || draft.HeightCm <= 0
            || draft.LengthCm <= 0
            || variants.Count is 0 or > MaxVariants)
        {
            return CatalogErrors.InvalidProduct;
        }

        // SKUs duplicados dentro do próprio payload.
        var normalizedSkus = variants.Select(v => ProductVariant.NormalizeSku(v.Sku)).ToList();
        if (normalizedSkus.Distinct(StringComparer.Ordinal).Count() != normalizedSkus.Count)
        {
            return CatalogErrors.SkuDuplicate;
        }

        var existingById = _variants.ToDictionary(v => v.Id);
        var incomingIds = variants.Where(v => v.Id is { } id && id != Guid.Empty).Select(v => v.Id!.Value).ToHashSet();

        // Impede remover variação que tem estoque reservado.
        foreach (var removed in _variants.Where(v => !incomingIds.Contains(v.Id)))
        {
            if (removed.StockReserved > 0)
            {
                return CatalogErrors.ProductHasReservations;
            }
        }

        var updatedList = new List<ProductVariant>(variants.Count);
        foreach (var vDraft in variants)
        {
            if (vDraft.Id is { } existingId && existingById.TryGetValue(existingId, out var existing))
            {
                var min30 = minRegularPriceLookup?.Invoke(existing.Id);
                var applied = existing.Apply(vDraft, now, min30);
                if (applied.IsFailure)
                {
                    return applied.Error;
                }

                updatedList.Add(existing);
            }
            else
            {
                var created = ProductVariant.Create(SellerId, Id, vDraft, now, null);
                if (created.IsFailure)
                {
                    return created.Error;
                }

                updatedList.Add(created.Value);
            }
        }

        CategoryId = draft.CategoryId;
        Name = name;
        if (string.IsNullOrEmpty(Slug))
        {
            Slug = SlugFor(name, Id);
        }

        Description = description;
        Brand = brand;
        WeightGrams = draft.WeightGrams;
        WidthCm = draft.WidthCm;
        HeightCm = draft.HeightCm;
        LengthCm = draft.LengthCm;
        Attributes = draft.Attributes is null
            ? []
            : draft.Attributes.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).ToDictionary(kv => kv.Key.Trim(), kv => kv.Value.Trim());
        _variants.Clear();
        _variants.AddRange(updatedList);
        UpdatedAt = now;
        return Result.Success();
    }

    public Result AddPhoto(ItemPhoto photo, DateTimeOffset now)
    {
        if (Photos.Count >= MaxPhotos)
        {
            return CatalogErrors.PhotosLimit;
        }

        Photos = [.. Photos, photo];
        UpdatedAt = now;
        return Result.Success();
    }

    public Result<ItemPhoto> RemovePhoto(Guid photoId, DateTimeOffset now)
    {
        var photo = Photos.SingleOrDefault(p => p.Id == photoId);
        if (photo is null)
        {
            return CatalogErrors.PhotoNotFound;
        }

        Photos = Photos.Where(p => p.Id != photoId).ToList();
        UpdatedAt = now;
        return photo;
    }

    public Result Publish(DateTimeOffset now)
    {
        if (Status == ItemStatus.Blocked)
        {
            return CatalogErrors.StatusTransition;
        }

        Status = ItemStatus.Active;
        BlockReason = null;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result Deactivate(DateTimeOffset now)
    {
        if (Status == ItemStatus.Blocked)
        {
            return CatalogErrors.StatusTransition;
        }

        Status = ItemStatus.Inactive;
        UpdatedAt = now;
        return Result.Success();
    }

    public bool Block(string reason, DateTimeOffset now)
    {
        if (Status == ItemStatus.Blocked && BlockReason == reason)
        {
            return false;
        }

        Status = ItemStatus.Blocked;
        BlockReason = reason;
        UpdatedAt = now;
        return true;
    }

    public bool Unblock(DateTimeOffset now)
    {
        if (Status != ItemStatus.Blocked)
        {
            return false;
        }

        Status = ItemStatus.Active;
        BlockReason = null;
        UpdatedAt = now;
        return true;
    }

    public static string SlugFor(string name, Guid id)
    {
        var normalized = name.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        var lastDash = false;
        foreach (var ch in normalized)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(ch);
                lastDash = false;
            }
            else if (!lastDash && sb.Length > 0)
            {
                sb.Append('-');
                lastDash = true;
            }

            if (sb.Length >= 80)
            {
                break;
            }
        }

        var baseSlug = sb.ToString().Trim('-');
        if (baseSlug.Length == 0)
        {
            baseSlug = "produto";
        }

        var suffix = id.ToString("N")[^6..];
        return $"{baseSlug}-{suffix}";
    }
}
