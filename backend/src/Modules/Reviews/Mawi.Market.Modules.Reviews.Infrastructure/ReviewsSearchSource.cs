using Microsoft.EntityFrameworkCore;
using Mawi.Market.Modules.Reviews.Contracts;

namespace Mawi.Market.Modules.Reviews.Infrastructure;

/// <summary>Notas médias das lojas para ordenação e exibição na busca (SPEC-SRC-001).</summary>
internal sealed class ReviewsSearchSource(ReviewsDbContext db) : IReviewsSearchSource
{
    public async Task<StoreRatingSnapshot?> GetStoreRatingAsync(Guid sellerId, CancellationToken cancellationToken)
    {
        var row = await db.StoreRatings.IgnoreQueryFilters()
            .AsNoTracking()
            .SingleOrDefaultAsync(r => r.SellerId == sellerId, cancellationToken);
        return row is null ? null : new StoreRatingSnapshot((double)(row.Average ?? 0m), row.ReviewCount);
    }

    public async Task<IReadOnlyDictionary<Guid, StoreRatingSnapshot>> ListStoreRatingsAsync(CancellationToken cancellationToken)
    {
        var rows = await db.StoreRatings.IgnoreQueryFilters()
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(
            r => r.SellerId,
            r => new StoreRatingSnapshot((double)(r.Average ?? 0m), r.ReviewCount));
    }
}
