using Microsoft.EntityFrameworkCore;
using Mawi.Market.Modules.Catalog.Contracts;
using Mawi.Market.Modules.Catalog.Domain;
using Mawi.Market.Modules.Catalog.Infrastructure.Persistence;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Modules.Catalog.Infrastructure;

/// <summary>Snapshot somente-leitura de produtos publicados para indexação no módulo search (SPEC-SRC-001).</summary>
internal sealed class CatalogSearchSource(CatalogDbContext db, IClock clock) : ICatalogSearchSource
{
    public async Task<ProductSearchSnapshot?> GetPublishedProductAsync(Guid productId, CancellationToken cancellationToken)
    {
        var product = await db.Products.IgnoreQueryFilters()
            .AsNoTracking()
            .Include(p => p.Variants)
            .SingleOrDefaultAsync(p => p.Id == productId && (p.Status == ItemStatus.Active || p.Status == ItemStatus.SoldOut), cancellationToken);
        return product is null ? null : Map(product, clock.UtcNow);
    }

    public async Task<IReadOnlyList<ProductSearchSnapshot>> ListPublishedProductsAsync(CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var products = await db.Products.IgnoreQueryFilters()
            .AsNoTracking()
            .Include(p => p.Variants)
            .Where(p => p.Status == ItemStatus.Active || p.Status == ItemStatus.SoldOut)
            .ToListAsync(cancellationToken);
        return products.Select(p => Map(p, now)).Where(s => s is not null).Select(s => s!).ToList();
    }

    private static ProductSearchSnapshot? Map(Product product, DateTimeOffset now)
    {
        var active = product.Variants.Where(v => v.Active).ToList();
        if (active.Count == 0)
        {
            return null;
        }

        var priced = active.Select(v => (Variant: v, Price: v.EffectivePriceAt(now))).OrderBy(x => x.Price.EffectivePriceCents).First();
        var priceCents = priced.Price.EffectivePriceCents;
        var originalCents = priced.Price.CompareAtPriceCents ?? priceCents;
        var hasPromo = priced.Price.CompareAtPriceCents is { } orig && orig > priceCents;
        var inStock = active.Any(v => v.AvailableStock > 0);
        var thumb = product.Photos.FirstOrDefault()?.ThumbKey is { } key ? $"/api/v1/public/files/{key}" : null;

        return new ProductSearchSnapshot(
            product.Id,
            product.SellerId,
            product.CategoryId,
            product.Name,
            product.Description,
            product.Brand,
            priceCents,
            originalCents,
            hasPromo,
            inStock,
            thumb,
            product.UpdatedAt);
    }
}
