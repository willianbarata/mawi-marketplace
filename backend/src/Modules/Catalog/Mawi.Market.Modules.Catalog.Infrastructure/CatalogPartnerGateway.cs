using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Modules.Catalog.Application;
using Mawi.Market.Modules.Catalog.Contracts;
using Mawi.Market.Modules.Catalog.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Modules.Catalog.Infrastructure;

/// <summary>Implementação de <see cref="ICatalogPartnerGateway"/> para a API de Parceiros (SPEC-PRT-001).</summary>
internal sealed class CatalogPartnerGateway(
    IRetailCatalogStore store,
    ISellerContextSetter sellerScope,
    ItemRules rules,
    IEventBus bus,
    IClock clock) : ICatalogPartnerGateway
{
    public async Task<IReadOnlyList<PartnerProductSnapshot>> ListProductsAsync(Guid sellerId, CancellationToken cancellationToken)
    {
        sellerScope.SetSeller(sellerId);
        var now = clock.UtcNow;
        var list = await store.ListProductsAsync(cancellationToken);
        return list.OrderByDescending(p => p.UpdatedAt).ThenBy(p => p.Name)
            .Select(p => Map(p, now))
            .ToList();
    }

    public async Task<Result<PartnerProductSnapshot>> UpsertProductAsync(Guid sellerId, PartnerProductUpsertInput input, CancellationToken cancellationToken)
    {
        sellerScope.SetSeller(sellerId);
        var category = await RetailMap.StoreCategoryAsync(rules, input.CategoryId, cancellationToken);
        if (category.IsFailure)
        {
            return category.Error;
        }

        if (input.Variants is null || input.Variants.Count == 0)
        {
            return Error.Validation("catalog.variants_required", "Informe ao menos uma variação.");
        }

        var now = clock.UtcNow;
        Product? existing = null;
        foreach (var v in input.Variants)
        {
            var normalized = ProductVariant.NormalizeSku(v.Sku);
            if (!string.IsNullOrEmpty(normalized))
            {
                existing = await store.FindProductByVariantNormalizedSkuAsync(normalized, cancellationToken);
                if (existing is not null)
                {
                    break;
                }
            }
        }

        var existingBySku = existing?.Variants.ToDictionary(v => v.NormalizedSku, v => v.Id, StringComparer.Ordinal)
            ?? new Dictionary<string, Guid>(StringComparer.Ordinal);
        var draft = new ProductDraft(
            input.CategoryId,
            input.Name,
            input.Description,
            input.Brand,
            input.WeightGrams,
            input.WidthCm,
            input.HeightCm,
            input.LengthCm,
            input.Attributes,
            input.Variants.Select(v =>
            {
                var norm = ProductVariant.NormalizeSku(v.Sku);
                Guid? variantId = existingBySku.TryGetValue(norm, out var id) ? id : null;
                return new VariantDraft(variantId, v.Sku, v.Name, v.Options, v.Barcode, v.PriceCents, v.PromoPriceCents, v.PromoStartsAt, v.PromoEndsAt, v.StockOnHand, v.Active);
            }).ToList());

        Product product;
        if (existing is null)
        {
            var created = Product.Create(sellerId, draft, now);
            if (created.IsFailure)
            {
                return created.Error;
            }

            product = created.Value;
            var skus = product.Variants.Select(v => v.NormalizedSku).ToList();
            if (await store.AnySkuExistsAsync(skus, null, cancellationToken))
            {
                return CatalogErrors.SkuDuplicate;
            }

            if (input.Publish)
            {
                var check = await RetailMap.PublishChecksAsync(rules, sellerId, product, category.Value, cancellationToken);
                if (check.IsFailure)
                {
                    return check.Error;
                }

                var pub = product.Publish(now);
                if (pub.IsFailure)
                {
                    return pub.Error;
                }
            }

            store.Add(product);
            foreach (var variant in product.Variants)
            {
                store.Add(VariantPriceHistory.Record(sellerId, variant.Id, variant.PriceCents, now));
            }
        }
        else
        {
            product = existing;
            var previousPrices = product.Variants.ToDictionary(v => v.Id, v => v.PriceCents);
            var previousAvailable = product.Variants.ToDictionary(v => v.Id, v => v.AvailableStock);
            var min30 = await store.MinRegularPricesSinceAsync(previousPrices.Keys.ToList(), now.Subtract(RetailMap.PromoHistoryWindow), cancellationToken);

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

            if (input.Publish && product.Status == ItemStatus.Draft)
            {
                var check = await RetailMap.PublishChecksAsync(rules, sellerId, product, category.Value, cancellationToken);
                if (check.IsFailure)
                {
                    return check.Error;
                }

                var pub = product.Publish(now);
                if (pub.IsFailure)
                {
                    return pub.Error;
                }
            }
            else if (product.IsListed)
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
                    await UpdateProductHandler.NotifyBackInStockAsync(store, bus, product, variant, now, cancellationToken);
                }
            }
        }

        if (product.Status is ItemStatus.Active or ItemStatus.SoldOut)
        {
            bus.Publish(new ProductSearchChangedIntegrationEvent(product.Id, product.SellerId, Deleted: false));
        }

        await store.SaveChangesAsync(cancellationToken);
        return Map(product, now);
    }

    public async Task<Result<PartnerStockBatchResult>> UpdateStockBatchAsync(Guid sellerId, IReadOnlyList<PartnerStockUpdateItem> items, CancellationToken cancellationToken)
    {
        if (items is null || items.Count == 0 || items.Count > 200)
        {
            return Error.Validation("partners.stock_batch_invalid", "Envie entre 1 e 200 SKUs por atualização de estoque.");
        }

        sellerScope.SetSeller(sellerId);
        var now = clock.UtcNow;
        var updatedCount = 0;
        var failures = new List<PartnerStockUpdateFailure>();
        var touchedProducts = new HashSet<Guid>();

        foreach (var item in items)
        {
            var norm = ProductVariant.NormalizeSku(item.Sku ?? string.Empty);
            if (string.IsNullOrEmpty(norm))
            {
                failures.Add(new PartnerStockUpdateFailure(item.Sku ?? string.Empty, "catalog.sku_invalid", "SKU inválido."));
                continue;
            }

            var product = await store.FindProductByVariantNormalizedSkuAsync(norm, cancellationToken);
            var variant = product?.Variants.SingleOrDefault(v => v.NormalizedSku == norm);
            if (product is null || variant is null)
            {
                failures.Add(new PartnerStockUpdateFailure(item.Sku ?? string.Empty, CatalogErrors.VariantNotFound.Code, CatalogErrors.VariantNotFound.Message));
                continue;
            }

            var oldAvail = variant.AvailableStock;
            var res = variant.SetStockOnHand(item.StockOnHand);
            if (res.IsFailure)
            {
                failures.Add(new PartnerStockUpdateFailure(item.Sku ?? string.Empty, res.Error.Code, res.Error.Message));
                continue;
            }

            if (oldAvail == 0 && variant.AvailableStock > 0)
            {
                await UpdateProductHandler.NotifyBackInStockAsync(store, bus, product, variant, now, cancellationToken);
            }

            if (product.Status is ItemStatus.Active or ItemStatus.SoldOut && touchedProducts.Add(product.Id))
            {
                bus.Publish(new ProductSearchChangedIntegrationEvent(product.Id, product.SellerId, Deleted: false));
            }

            updatedCount++;
        }

        if (updatedCount > 0)
        {
            await store.SaveChangesAsync(cancellationToken);
        }

        return new PartnerStockBatchResult(updatedCount, failures);
    }

    private static PartnerProductSnapshot Map(Product p, DateTimeOffset now) => new(
        p.Id,
        p.CategoryId,
        p.Name,
        p.Slug,
        p.Description,
        p.Brand,
        CatalogMap.Status(p.Status),
        p.Variants.Select(v =>
        {
            var (effective, _) = v.EffectivePriceAt(now);
            return new PartnerVariantSnapshot(v.Id, v.Sku, v.Name, v.Options, v.Barcode, v.PriceCents, effective, v.StockOnHand, v.StockReserved, v.AvailableStock, v.Active);
        }).ToList(),
        p.UpdatedAt);
}
