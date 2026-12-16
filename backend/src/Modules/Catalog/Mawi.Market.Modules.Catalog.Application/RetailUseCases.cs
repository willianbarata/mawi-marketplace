using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Catalog.Contracts;
using Mawi.Market.Modules.Catalog.Domain;
using Mawi.Market.Modules.Ordering.Contracts;
using Mawi.Market.Modules.Partners.Contracts;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Modules.Taxonomy.Contracts;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Modules.Catalog.Application;

// ---------- Porta de persistência do varejo ----------

public interface IRetailCatalogStore
{
    Task<Product?> GetProductAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<Product>> ListProductsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<Product>> ProductsOfAnyAsync(Guid sellerId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Product>> ProductsOfAnyByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<IReadOnlyList<Product>> ProductsOfAnyInCategoriesAsync(IReadOnlyCollection<Guid> categoryIds, Guid? sellerId, CancellationToken cancellationToken);

    Task<bool> AnyProductInCategoriesAsync(IReadOnlyCollection<Guid> categoryIds, CancellationToken cancellationToken);

    Task<bool> AnySkuExistsAsync(IReadOnlyCollection<string> normalizedSkus, Guid? excludeProductId, CancellationToken cancellationToken);

    Task<Product?> FindProductByVariantNormalizedSkuAsync(string normalizedSku, CancellationToken cancellationToken);

    Task<Dictionary<Guid, long>> MinRegularPricesSinceAsync(IReadOnlyCollection<Guid> variantIds, DateTimeOffset since, CancellationToken cancellationToken);

    Task<IReadOnlyList<StockAlert>> ListPendingAlertsForVariantAsync(Guid variantId, CancellationToken cancellationToken);

    Task<bool> HasPendingAlertAsync(Guid variantId, Guid accountId, CancellationToken cancellationToken);

    Task<Product?> FindAnyProductByIdAsync(Guid productId, CancellationToken cancellationToken);

    void Add(Product product);

    void Remove(Product product);

    void Add(VariantPriceHistory entry);

    void Add(StockAlert alert);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

// ---------- DTOs ----------

public sealed record ProductVariantRequest(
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

public sealed record ProductRequest(
    Guid CategoryId,
    string Name,
    string? Description,
    string? Brand,
    int WeightGrams,
    int WidthCm,
    int HeightCm,
    int LengthCm,
    IReadOnlyDictionary<string, string>? Attributes,
    IReadOnlyList<ProductVariantRequest> Variants);

public sealed record ProductVariantDto(
    Guid Id,
    string Sku,
    string Name,
    IReadOnlyDictionary<string, string> Options,
    string? Barcode,
    long PriceCents,
    long? PromoPriceCents,
    DateTimeOffset? PromoStartsAt,
    DateTimeOffset? PromoEndsAt,
    long EffectivePriceCents,
    long? CompareAtPriceCents,
    int StockOnHand,
    int StockReserved,
    int AvailableStock,
    bool Active);

public sealed record ProductDto(
    Guid Id,
    Guid CategoryId,
    string Name,
    string Slug,
    string? Description,
    string? Brand,
    int WeightGrams,
    int WidthCm,
    int HeightCm,
    int LengthCm,
    IReadOnlyDictionary<string, string> Attributes,
    string Status,
    string? BlockReason,
    IReadOnlyList<PhotoDto> Photos,
    IReadOnlyList<ProductVariantDto> Variants,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record PublicProductVariantDto(
    Guid Id,
    string Sku,
    string Name,
    IReadOnlyDictionary<string, string> Options,
    long PriceCents,
    long? CompareAtPriceCents,
    int AvailableStock,
    bool Available,
    bool SoldOut);

public sealed record PublicProductDto(
    Guid Id,
    Guid CategoryId,
    string Name,
    string Slug,
    string? Description,
    string? Brand,
    int WeightGrams,
    int WidthCm,
    int HeightCm,
    int LengthCm,
    IReadOnlyDictionary<string, string> Attributes,
    IReadOnlyList<PhotoDto> Photos,
    long MinPriceCents,
    bool Available,
    bool SoldOut,
    IReadOnlyList<PublicProductVariantDto> Variants);

public sealed record PublicProductsDto(
    string SellerSlug,
    string TradeName,
    StoreStatusView Status,
    IReadOnlyList<PublicProductDto> Products,
    string? LogoUrl = null,
    string? LogoThumbUrl = null,
    string? CoverUrl = null,
    string? CoverThumbUrl = null);

public sealed record AdjustStockRequest(int StockOnHand);

public sealed record StockAlertRequest(Guid ProductId, Guid VariantId);

public sealed record ImportLineErrorDto(int LineNumber, string? Sku, string Field, string Code, string Message);

public sealed record ImportProductsResultDto(int TotalRows, int Created, int Updated, int Failed, IReadOnlyList<ImportLineErrorDto> Errors);

internal static class RetailMap
{
    public const string StoresVertical = "stores";
    public static readonly TimeSpan PromoHistoryWindow = TimeSpan.FromDays(30);

    public static ProductDraft Draft(ProductRequest r) => new(
        r.CategoryId,
        r.Name,
        r.Description,
        r.Brand,
        r.WeightGrams,
        r.WidthCm,
        r.HeightCm,
        r.LengthCm,
        r.Attributes,
        (r.Variants ?? []).Select(v => new VariantDraft(
            v.Id, v.Sku, v.Name, v.Options, v.Barcode, v.PriceCents,
            v.PromoPriceCents, v.PromoStartsAt, v.PromoEndsAt, v.StockOnHand, v.Active)).ToList());

    public static ProductVariantDto Variant(ProductVariant v, DateTimeOffset now)
    {
        var (effective, compareAt) = v.EffectivePriceAt(now);
        return new ProductVariantDto(
            v.Id, v.Sku, v.Name, v.Options, v.Barcode, v.PriceCents,
            v.PromoPriceCents, v.PromoStartsAt, v.PromoEndsAt,
            effective, compareAt, v.StockOnHand, v.StockReserved, v.AvailableStock, v.Active);
    }

    public static IReadOnlyList<PhotoDto> Photos(Product p) =>
        p.Photos.Select(ph => new PhotoDto(ph.Id, FileUrls.Public(ph.Key), FileUrls.Public(ph.ThumbKey))).ToList();

    public static ProductDto Product(Product p, DateTimeOffset now) => new(
        p.Id, p.CategoryId, p.Name, p.Slug, p.Description, p.Brand,
        p.WeightGrams, p.WidthCm, p.HeightCm, p.LengthCm,
        p.Attributes, CatalogMap.Status(p.Status), p.BlockReason,
        Photos(p),
        p.Variants.Select(v => Variant(v, now)).ToList(),
        p.CreatedAt, p.UpdatedAt);

    public static PublicProductDto PublicProduct(Product p, bool storeOpen, DateTimeOffset now)
    {
        var variants = p.Variants
            .Where(v => v.Active)
            .Select(v =>
            {
                var (effective, compareAt) = v.EffectivePriceAt(now);
                var soldOut = v.AvailableStock <= 0;
                return new PublicProductVariantDto(v.Id, v.Sku, v.Name, v.Options, effective, compareAt, v.AvailableStock, storeOpen && !soldOut, soldOut);
            })
            .ToList();
        var minPrice = variants.Count > 0 ? variants.Min(v => v.PriceCents) : 0;
        var soldOutProduct = variants.Count == 0 || variants.All(v => v.SoldOut);
        return new PublicProductDto(
            p.Id, p.CategoryId, p.Name, p.Slug, p.Description, p.Brand,
            p.WeightGrams, p.WidthCm, p.HeightCm, p.LengthCm,
            p.Attributes, Photos(p), minPrice, storeOpen && !soldOutProduct, soldOutProduct, variants);
    }

    public static async Task<Result<CategoryRef>> StoreCategoryAsync(ItemRules rules, Guid categoryId, CancellationToken ct)
    {
        var category = await rules.CategoryFor(categoryId, ct);
        if (category.IsFailure)
        {
            return category.Error;
        }

        return string.Equals(category.Value.Vertical, StoresVertical, StringComparison.OrdinalIgnoreCase)
            ? category.Value
            : CatalogErrors.CategoryWrongVertical;
    }

    public static async Task<Result> PublishChecksAsync(ItemRules rules, Guid sellerId, Product product, CategoryRef category, CancellationToken ct)
    {
        if (!ItemRules.AttributesOk(product.Attributes, category))
        {
            return CatalogErrors.AttributesMissing;
        }

        if (await rules.MissingLicense(sellerId, category, ct) is not null)
        {
            return ItemRules.LicenseRequired;
        }

        return Result.Success();
    }

    /// <summary>RN-INT-01: bloqueia alterações manuais de catálogo/estoque no Portal quando houver integrador ativo.</summary>
    public static async Task<Result> CheckNotManagedByPartnerAsync(
        IPartnerIntegrationGuard? guard,
        Guid sellerId,
        bool forStock,
        CancellationToken ct)
    {
        if (guard is null)
        {
            return Result.Success();
        }

        var manager = await guard.GetActiveCatalogManagerAsync(sellerId, forStock, ct);
        return manager is null
            ? Result.Success()
            : Error.Conflict(
                "catalog.managed_by_partner",
                $"O catálogo desta loja é gerenciado pela integração {manager.ApplicationName}. Desvincule na aba Integrações para editar manualmente.");
    }
}

// ---------- Portal: CRUD de produtos de varejo ----------

public sealed record ListSellerProductsQuery : IQuery<IReadOnlyList<ProductDto>>;

internal sealed class ListSellerProductsHandler(IRetailCatalogStore store, IClock clock)
    : IQueryHandler<ListSellerProductsQuery, IReadOnlyList<ProductDto>>
{
    public async Task<Result<IReadOnlyList<ProductDto>>> Handle(ListSellerProductsQuery request, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var list = await store.ListProductsAsync(cancellationToken);
        return list.OrderByDescending(p => p.UpdatedAt).ThenBy(p => p.Name)
            .Select(p => RetailMap.Product(p, now))
            .ToList();
    }
}

public sealed record GetSellerProductQuery(Guid Id) : IQuery<ProductDto>;

internal sealed class GetSellerProductHandler(IRetailCatalogStore store, IClock clock)
    : IQueryHandler<GetSellerProductQuery, ProductDto>
{
    public async Task<Result<ProductDto>> Handle(GetSellerProductQuery request, CancellationToken cancellationToken)
    {
        var product = await store.GetProductAsync(request.Id, cancellationToken);
        return product is null ? CatalogErrors.ProductNotFound : RetailMap.Product(product, clock.UtcNow);
    }
}

public sealed record CreateProductCommand(ProductRequest Body) : ICommand<ProductDto>;

internal sealed class CreateProductHandler(
    IRetailCatalogStore store,
    ISellerContext context,
    ICurrentUser user,
    ISellerDirectory sellers,
    ItemRules rules,
    IEventBus bus,
    IClock clock,
    IPartnerIntegrationGuard? partnerGuard = null)
    : ICommandHandler<CreateProductCommand, ProductDto>
{
    public async Task<Result<ProductDto>> Handle(CreateProductCommand request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        if (!await Roles.CanEdit(sellers, user, sellerId, cancellationToken))
        {
            return Roles.Forbidden;
        }

        var partnerCheck = await RetailMap.CheckNotManagedByPartnerAsync(partnerGuard, sellerId, forStock: false, cancellationToken);
        if (partnerCheck.IsFailure)
        {
            return partnerCheck.Error;
        }

        var category = await RetailMap.StoreCategoryAsync(rules, request.Body.CategoryId, cancellationToken);
        if (category.IsFailure)
        {
            return category.Error;
        }

        var now = clock.UtcNow;
        var draft = RetailMap.Draft(request.Body);
        var created = Product.Create(sellerId, draft, now);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var product = created.Value;
        var skus = product.Variants.Select(v => v.NormalizedSku).ToList();
        if (await store.AnySkuExistsAsync(skus, null, cancellationToken))
        {
            return CatalogErrors.SkuDuplicate;
        }

        store.Add(product);
        foreach (var variant in product.Variants)
        {
            store.Add(VariantPriceHistory.Record(sellerId, variant.Id, variant.PriceCents, now));
        }

        if (product.Status is ItemStatus.Active or ItemStatus.SoldOut)
        {
            bus.Publish(new ProductSearchChangedIntegrationEvent(product.Id, product.SellerId, Deleted: false));
        }

        await store.SaveChangesAsync(cancellationToken);
        return RetailMap.Product(product, now);
    }
}

public sealed record UpdateProductCommand(Guid Id, ProductRequest Body) : ICommand<ProductDto>;

internal sealed class UpdateProductHandler(
    IRetailCatalogStore store,
    ISellerContext context,
    ICurrentUser user,
    ISellerDirectory sellers,
    ItemRules rules,
    IEventBus bus,
    IClock clock,
    IPartnerIntegrationGuard? partnerGuard = null)
    : ICommandHandler<UpdateProductCommand, ProductDto>
{
    public async Task<Result<ProductDto>> Handle(UpdateProductCommand request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        if (!await Roles.CanEdit(sellers, user, sellerId, cancellationToken))
        {
            return Roles.Forbidden;
        }

        var partnerCheck = await RetailMap.CheckNotManagedByPartnerAsync(partnerGuard, sellerId, forStock: false, cancellationToken);
        if (partnerCheck.IsFailure)
        {
            return partnerCheck.Error;
        }

        var product = await store.GetProductAsync(request.Id, cancellationToken);
        if (product is null)
        {
            return CatalogErrors.ProductNotFound;
        }

        var category = await RetailMap.StoreCategoryAsync(rules, request.Body.CategoryId, cancellationToken);
        if (category.IsFailure)
        {
            return category.Error;
        }

        var now = clock.UtcNow;
        var previousPrices = product.Variants.ToDictionary(v => v.Id, v => v.PriceCents);
        var previousAvailable = product.Variants.ToDictionary(v => v.Id, v => v.AvailableStock);
        var min30 = await store.MinRegularPricesSinceAsync(previousPrices.Keys.ToList(), now.Subtract(RetailMap.PromoHistoryWindow), cancellationToken);

        var draft = RetailMap.Draft(request.Body);
        var updated = product.Update(draft, now, id => min30.TryGetValue(id, out var min) ? min : null);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        var skus = product.Variants.Select(v => v.NormalizedSku).ToList();
        if (await store.AnySkuExistsAsync(skus, product.Id, cancellationToken))
        {
            return CatalogErrors.SkuDuplicate;
        }

        if (product.IsListed)
        {
            var check = await RetailMap.PublishChecksAsync(rules, sellerId, product, category.Value, cancellationToken);
            if (check.IsFailure)
            {
                return check.Error;
            }
        }

        foreach (var variant in product.Variants)
        {
            if (!previousPrices.TryGetValue(variant.Id, out var oldPrice) || oldPrice != variant.PriceCents)
            {
                store.Add(VariantPriceHistory.Record(sellerId, variant.Id, variant.PriceCents, now));
            }

            if (previousAvailable.TryGetValue(variant.Id, out var oldAvail) && oldAvail == 0 && variant.AvailableStock > 0)
            {
                await NotifyBackInStockAsync(store, bus, product, variant, now, cancellationToken);
            }
        }

        if (product.Status is ItemStatus.Active or ItemStatus.SoldOut)
        {
            bus.Publish(new ProductSearchChangedIntegrationEvent(product.Id, product.SellerId, Deleted: false));
        }

        await store.SaveChangesAsync(cancellationToken);
        return RetailMap.Product(product, now);
    }

    internal static async Task NotifyBackInStockAsync(IRetailCatalogStore store, IEventBus bus, Product product, ProductVariant variant, DateTimeOffset now, CancellationToken ct)
    {
        var pending = await store.ListPendingAlertsForVariantAsync(variant.Id, ct);
        if (pending.Count == 0)
        {
            return;
        }

        var accounts = new List<Guid>(pending.Count);
        foreach (var alert in pending)
        {
            alert.MarkNotified(now);
            accounts.Add(alert.AccountId);
        }

        bus.Publish(new ProductBackInStockIntegrationEvent(product.SellerId, product.Id, variant.Id, product.Name, variant.Name, accounts));
    }
}

public sealed record DeleteProductCommand(Guid Id) : ICommand;

internal sealed class DeleteProductHandler(
    IRetailCatalogStore store,
    ISellerContext context,
    ICurrentUser user,
    ISellerDirectory sellers,
    IFileStorage files,
    IEventBus bus,
    IPartnerIntegrationGuard? partnerGuard = null)
    : ICommandHandler<DeleteProductCommand>
{
    public async Task<Result> Handle(DeleteProductCommand request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        if (!await Roles.CanEdit(sellers, user, sellerId, cancellationToken))
        {
            return Roles.Forbidden;
        }

        var partnerCheck = await RetailMap.CheckNotManagedByPartnerAsync(partnerGuard, sellerId, forStock: false, cancellationToken);
        if (partnerCheck.IsFailure)
        {
            return partnerCheck.Error;
        }

        var product = await store.GetProductAsync(request.Id, cancellationToken);
        if (product is null)
        {
            return CatalogErrors.ProductNotFound;
        }

        if (product.Variants.Any(v => v.StockReserved > 0))
        {
            return CatalogErrors.ProductHasReservations;
        }

        var photos = product.Photos.ToList();
        store.Remove(product);
        bus.Publish(new ProductSearchChangedIntegrationEvent(product.Id, product.SellerId, Deleted: true));
        await store.SaveChangesAsync(cancellationToken);

        foreach (var photo in photos)
        {
            await files.DeleteAsync(photo.Key, cancellationToken);
            await files.DeleteAsync(photo.ThumbKey, cancellationToken);
        }

        return Result.Success();
    }
}

public sealed record PublishProductCommand(Guid Id) : ICommand;

internal sealed class PublishProductHandler(
    IRetailCatalogStore store,
    ISellerContext context,
    ICurrentUser user,
    ISellerDirectory sellers,
    ItemRules rules,
    IEventBus bus,
    IClock clock,
    IPartnerIntegrationGuard? partnerGuard = null)
    : ICommandHandler<PublishProductCommand>
{
    public async Task<Result> Handle(PublishProductCommand request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        if (!await Roles.CanEdit(sellers, user, sellerId, cancellationToken))
        {
            return Roles.Forbidden;
        }

        var partnerCheck = await RetailMap.CheckNotManagedByPartnerAsync(partnerGuard, sellerId, forStock: false, cancellationToken);
        if (partnerCheck.IsFailure)
        {
            return partnerCheck.Error;
        }

        var product = await store.GetProductAsync(request.Id, cancellationToken);
        if (product is null)
        {
            return CatalogErrors.ProductNotFound;
        }

        var category = await RetailMap.StoreCategoryAsync(rules, product.CategoryId, cancellationToken);
        if (category.IsFailure)
        {
            return category.Error;
        }

        var check = await RetailMap.PublishChecksAsync(rules, sellerId, product, category.Value, cancellationToken);
        if (check.IsFailure)
        {
            return check.Error;
        }

        var published = product.Publish(clock.UtcNow);
        if (published.IsFailure)
        {
            return published.Error;
        }

        bus.Publish(new ProductSearchChangedIntegrationEvent(product.Id, product.SellerId, Deleted: false));
        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record DeactivateProductCommand(Guid Id) : ICommand;

internal sealed class DeactivateProductHandler(
    IRetailCatalogStore store,
    ISellerContext context,
    ICurrentUser user,
    ISellerDirectory sellers,
    IEventBus bus,
    IClock clock,
    IPartnerIntegrationGuard? partnerGuard = null)
    : ICommandHandler<DeactivateProductCommand>
{
    public async Task<Result> Handle(DeactivateProductCommand request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        if (!await Roles.CanEdit(sellers, user, sellerId, cancellationToken))
        {
            return Roles.Forbidden;
        }

        var partnerCheck = await RetailMap.CheckNotManagedByPartnerAsync(partnerGuard, sellerId, forStock: false, cancellationToken);
        if (partnerCheck.IsFailure)
        {
            return partnerCheck.Error;
        }

        var product = await store.GetProductAsync(request.Id, cancellationToken);
        if (product is null)
        {
            return CatalogErrors.ProductNotFound;
        }

        var result = product.Deactivate(clock.UtcNow);
        if (result.IsFailure)
        {
            return result.Error;
        }

        bus.Publish(new ProductSearchChangedIntegrationEvent(product.Id, product.SellerId, Deleted: true));
        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record UploadProductPhotoCommand(Guid ProductId, byte[] Bytes) : ICommand<ProductDto>;

internal sealed class UploadProductPhotoHandler(
    IRetailCatalogStore store,
    ISellerContext context,
    ICurrentUser user,
    ISellerDirectory sellers,
    IFileStorage files,
    IImageProcessor images,
    IEventBus bus,
    IClock clock)
    : ICommandHandler<UploadProductPhotoCommand, ProductDto>
{
    public async Task<Result<ProductDto>> Handle(UploadProductPhotoCommand request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        if (!await Roles.CanEdit(sellers, user, sellerId, cancellationToken))
        {
            return Roles.Forbidden;
        }

        var product = await store.GetProductAsync(request.ProductId, cancellationToken);
        if (product is null)
        {
            return CatalogErrors.ProductNotFound;
        }

        if (product.Photos.Count >= Product.MaxPhotos)
        {
            return CatalogErrors.PhotosLimit;
        }

        var image = request.Bytes.Length > 0 && request.Bytes.Length <= FileKinds.MaxImageBytes ? images.Process(request.Bytes, 400) : null;
        if (image is null)
        {
            return CatalogErrors.PhotoInvalid;
        }

        var id = Guid.CreateVersion7();
        var ext = image.ContentType switch { "image/png" => "png", "image/webp" => "webp", _ => "jpg" };
        var photo = new ItemPhoto(id, $"public/catalog/products/{sellerId:N}/{product.Id:N}/{id:N}.{ext}", $"public/catalog/products/{sellerId:N}/{product.Id:N}/{id:N}_thumb.jpg");
        await files.PutAsync(photo.Key, new MemoryStream(image.Original), image.ContentType, cancellationToken);
        await files.PutAsync(photo.ThumbKey, new MemoryStream(image.Thumbnail), "image/jpeg", cancellationToken);

        var now = clock.UtcNow;
        var added = product.AddPhoto(photo, now);
        if (added.IsFailure)
        {
            await files.DeleteAsync(photo.Key, cancellationToken);
            await files.DeleteAsync(photo.ThumbKey, cancellationToken);
            return added.Error;
        }

        if (product.Status is ItemStatus.Active or ItemStatus.SoldOut)
        {
            bus.Publish(new ProductSearchChangedIntegrationEvent(product.Id, product.SellerId, Deleted: false));
        }

        await store.SaveChangesAsync(cancellationToken);
        return RetailMap.Product(product, now);
    }
}

public sealed record DeleteProductPhotoCommand(Guid ProductId, Guid PhotoId) : ICommand;

internal sealed class DeleteProductPhotoHandler(
    IRetailCatalogStore store,
    ISellerContext context,
    ICurrentUser user,
    ISellerDirectory sellers,
    IFileStorage files,
    IClock clock)
    : ICommandHandler<DeleteProductPhotoCommand>
{
    public async Task<Result> Handle(DeleteProductPhotoCommand request, CancellationToken cancellationToken)
    {
        if (!await Roles.CanEdit(sellers, user, context.RequireSellerId(), cancellationToken))
        {
            return Roles.Forbidden;
        }

        var product = await store.GetProductAsync(request.ProductId, cancellationToken);
        if (product is null)
        {
            return CatalogErrors.ProductNotFound;
        }

        var removed = product.RemovePhoto(request.PhotoId, clock.UtcNow);
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        await store.SaveChangesAsync(cancellationToken);
        await files.DeleteAsync(removed.Value.Key, cancellationToken);
        await files.DeleteAsync(removed.Value.ThumbKey, cancellationToken);
        return Result.Success();
    }
}

/// <summary>RN-CAT2-07: dono, gerente ou atendente ajusta estoque físico; avisa clientes se sair de 0 para > 0.</summary>
public sealed record AdjustVariantStockCommand(Guid ProductId, Guid VariantId, int StockOnHand) : ICommand<ProductVariantDto>;

internal sealed class AdjustVariantStockHandler(
    IRetailCatalogStore store,
    ISellerContext context,
    ICurrentUser user,
    ISellerDirectory sellers,
    IEventBus bus,
    IClock clock,
    IPartnerIntegrationGuard? partnerGuard = null)
    : ICommandHandler<AdjustVariantStockCommand, ProductVariantDto>
{
    public async Task<Result<ProductVariantDto>> Handle(AdjustVariantStockCommand request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        var role = user.UserId is { } accountId ? await sellers.GetRoleAsync(sellerId, accountId, cancellationToken) : null;
        if (role is not (SellerRoleNames.Owner or SellerRoleNames.Manager or SellerRoleNames.Attendant))
        {
            return Roles.Forbidden;
        }

        var partnerCheck = await RetailMap.CheckNotManagedByPartnerAsync(partnerGuard, sellerId, forStock: true, cancellationToken);
        if (partnerCheck.IsFailure)
        {
            return partnerCheck.Error;
        }

        var product = await store.GetProductAsync(request.ProductId, cancellationToken);
        if (product is null)
        {
            return CatalogErrors.ProductNotFound;
        }

        var variant = product.Variants.SingleOrDefault(v => v.Id == request.VariantId);
        if (variant is null)
        {
            return CatalogErrors.VariantNotFound;
        }

        var oldAvailable = variant.AvailableStock;
        var updated = variant.SetStockOnHand(request.StockOnHand);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        var now = clock.UtcNow;
        if (oldAvailable == 0 && variant.AvailableStock > 0)
        {
            await UpdateProductHandler.NotifyBackInStockAsync(store, bus, product, variant, now, cancellationToken);
        }

        if (product.Status is ItemStatus.Active or ItemStatus.SoldOut)
        {
            bus.Publish(new ProductSearchChangedIntegrationEvent(product.Id, product.SellerId, Deleted: false));
        }

        await store.SaveChangesAsync(cancellationToken);
        return RetailMap.Variant(variant, now);
    }
}

// ---------- Vitrine pública e "avise-me" ----------

public sealed record ListPublicProductsQuery(string Slug) : IQuery<PublicProductsDto>;

internal sealed class ListPublicProductsHandler(
    IRetailCatalogStore store,
    ISellerDirectory sellers,
    IStoreAvailability availability,
    IClock clock)
    : IQueryHandler<ListPublicProductsQuery, PublicProductsDto>
{
    public async Task<Result<PublicProductsDto>> Handle(ListPublicProductsQuery request, CancellationToken cancellationToken)
    {
        var seller = await sellers.FindVisibleBySlugAsync(request.Slug, cancellationToken);
        if (seller is null)
        {
            return Error.NotFound("sellers.not_found", "Loja não encontrada.");
        }

        var status = await availability.GetStatusAsync(seller.Id, cancellationToken);
        var now = clock.UtcNow;
        var products = await store.ProductsOfAnyAsync(seller.Id, cancellationToken);
        var listed = products
            .Where(p => p.IsListed)
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(p => RetailMap.PublicProduct(p, status.IsOpen, now))
            .ToList();

        return new PublicProductsDto(
            seller.Slug,
            seller.TradeName,
            new StoreStatusView(status.State, status.Until),
            listed,
            seller.LogoUrl,
            seller.LogoThumbUrl,
            seller.CoverUrl,
            seller.CoverThumbUrl);
    }
}

/// <summary>RN-MKT-01 / RN-CAT2-03: consumidor pede para ser avisado quando uma variação esgotada voltar ao estoque.</summary>
public sealed record SubscribeStockAlertCommand(Guid ProductId, Guid VariantId) : ICommand;

internal sealed class SubscribeStockAlertHandler(
    IRetailCatalogStore store,
    ICurrentUser user,
    ISellerDirectory sellers,
    ISellerContextSetter scope,
    IClock clock)
    : ICommandHandler<SubscribeStockAlertCommand>
{
    public async Task<Result> Handle(SubscribeStockAlertCommand request, CancellationToken cancellationToken)
    {
        var accountId = user.UserId!.Value;
        var product = await store.FindAnyProductByIdAsync(request.ProductId, cancellationToken);
        if (product is null || !product.IsListed)
        {
            return CatalogErrors.ProductNotFound;
        }

        if (await sellers.FindVisibleAsync(product.SellerId, cancellationToken) is null)
        {
            return CatalogErrors.ProductNotFound;
        }

        var variant = product.Variants.SingleOrDefault(v => v.Id == request.VariantId && v.Active);
        if (variant is null)
        {
            return CatalogErrors.VariantNotFound;
        }

        if (variant.AvailableStock > 0)
        {
            return Error.Conflict("catalog.in_stock", "Esta variação já está disponível em estoque.");
        }

        if (await store.HasPendingAlertAsync(variant.Id, accountId, cancellationToken))
        {
            return Result.Success();
        }

        scope.SetSeller(product.SellerId);
        try
        {
            store.Add(new StockAlert(product.SellerId, product.Id, variant.Id, accountId, clock.UtcNow));
            await store.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            scope.Clear();
        }

        return Result.Success();
    }
}

/// <summary>Redundância idempotente via Outbox: pedido cancelado, recusado ou expirado libera eventual reserva de estoque.</summary>
internal sealed class ReleaseStockOnOrderTerminated(IInventoryService inventory)
    : IIntegrationEventHandler<OrderStatusChangedIntegrationEvent>
{
    public async Task Handle(OrderStatusChangedIntegrationEvent integrationEvent, CancellationToken cancellationToken)
    {
        if (integrationEvent.Status is OrderStatuses.Cancelled or OrderStatuses.Rejected or OrderStatuses.Expired)
        {
            await inventory.ReleaseAsync(integrationEvent.OrderId, cancellationToken);
        }
    }
}
