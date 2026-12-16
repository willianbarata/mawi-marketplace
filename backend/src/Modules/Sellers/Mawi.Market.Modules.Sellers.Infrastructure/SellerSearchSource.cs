using Microsoft.EntityFrameworkCore;
using Mawi.Market.Modules.Geo.Contracts;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Modules.Sellers.Domain;
using Mawi.Market.Modules.Sellers.Infrastructure.Persistence;

namespace Mawi.Market.Modules.Sellers.Infrastructure;

/// <summary>Snapshot somente-leitura de lojas aprovadas em cidades abertas para o módulo search (SPEC-SRC-001).</summary>
internal sealed class SellerSearchSource(SellersDbContext db, ICityDirectory cities) : ISellerSearchSource
{
    public async Task<SellerSearchSnapshot?> GetVisibleSellerAsync(Guid sellerId, CancellationToken cancellationToken)
    {
        var seller = await db.Sellers.IgnoreQueryFilters()
            .AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == new SellerId(sellerId) && s.Status == SellerStatus.Approved, cancellationToken);
        if (seller?.Address is null)
        {
            return null;
        }

        var city = await cities.FindByNameAsync(seller.Address.City, seller.Address.State, cancellationToken);
        return city is { IsOpen: true } ? Map(seller) : null;
    }

    public async Task<IReadOnlyList<SellerSearchSnapshot>> ListVisibleSellersAsync(CancellationToken cancellationToken)
    {
        var approved = await db.Sellers.IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.Status == SellerStatus.Approved)
            .ToListAsync(cancellationToken);

        var openCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var result = new List<SellerSearchSnapshot>(approved.Count);
        foreach (var seller in approved)
        {
            if (seller.Address is null)
            {
                continue;
            }

            var key = $"{seller.Address.City}|{seller.Address.State}";
            if (!openCache.TryGetValue(key, out var isOpen))
            {
                var city = await cities.FindByNameAsync(seller.Address.City, seller.Address.State, cancellationToken);
                isOpen = city is { IsOpen: true };
                openCache[key] = isOpen;
            }

            if (isOpen)
            {
                result.Add(Map(seller));
            }
        }

        return result;
    }

    private static SellerSearchSnapshot Map(Seller seller) => new(
        seller.Id.Value,
        seller.Slug,
        seller.TradeName,
        seller.Address!.District,
        seller.Address.City,
        seller.Address.State,
        seller.LogoThumbKey is { } key ? $"/api/v1/public/files/{key}" : null,
        seller.SubmittedAt ?? seller.CreatedAt);
}
