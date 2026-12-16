using Microsoft.EntityFrameworkCore;
using Mawi.Market.Modules.Geo.Contracts;
using Mawi.Market.Modules.Geo.Infrastructure.Persistence;

namespace Mawi.Market.Modules.Geo.Infrastructure;

/// <summary>Origens geográficas das áreas de entrega das lojas para busca por distância (SPEC-SRC-001).</summary>
internal sealed class GeoSearchSource(GeoDbContext db) : IGeoSearchSource
{
    public async Task<SellerGeoOrigin?> GetSellerOriginAsync(Guid sellerId, CancellationToken cancellationToken)
    {
        var area = await db.DeliveryAreas.IgnoreQueryFilters()
            .AsNoTracking()
            .SingleOrDefaultAsync(a => a.SellerId == sellerId, cancellationToken);
        return area?.Origin is { } origin ? new SellerGeoOrigin(area.SellerId, origin.Y, origin.X, area.Bands.Count > 0) : null;
    }

    public async Task<IReadOnlyDictionary<Guid, SellerGeoOrigin>> ListSellerOriginsAsync(CancellationToken cancellationToken)
    {
        var areas = await db.DeliveryAreas.IgnoreQueryFilters()
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return areas
            .Where(a => a.Origin is not null)
            .ToDictionary(
                a => a.SellerId,
                a => new SellerGeoOrigin(a.SellerId, a.Origin!.Y, a.Origin.X, a.Bands.Count > 0));
    }
}
