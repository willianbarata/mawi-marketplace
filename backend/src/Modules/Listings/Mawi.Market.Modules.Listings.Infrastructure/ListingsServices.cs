using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Listings.Application;
using Mawi.Market.Modules.Listings.Contracts;
using Mawi.Market.Modules.Listings.Domain;
using Mawi.Market.Modules.Listings.Infrastructure.Persistence;
using Mawi.Market.Modules.Taxonomy.Contracts;

namespace Mawi.Market.Modules.Listings.Infrastructure;

internal sealed class ListingsStore(ListingsDbContext db) : IListingsStore
{
    public Task<Listing?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        db.Listings.SingleOrDefaultAsync(l => l.Id == id, cancellationToken);

    public Task<Listing?> GetPublicBySlugAsync(string slug, CancellationToken cancellationToken) =>
        db.Listings.AsNoTracking().SingleOrDefaultAsync(l => l.Slug == slug && l.Status == ListingStatus.Published, cancellationToken);

    public async Task<IReadOnlyList<Listing>> ListByOwnerAsync(Guid ownerAccountId, CancellationToken cancellationToken) =>
        await db.Listings.AsNoTracking()
            .Where(l => l.OwnerAccountId == ownerAccountId && l.Status != ListingStatus.Removed)
            .OrderByDescending(l => l.UpdatedAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Listing>> ListActiveByOwnerAsync(Guid ownerAccountId, Guid? excludeListingId, CancellationToken cancellationToken) =>
        await db.Listings.AsNoTracking()
            .Where(l => l.OwnerAccountId == ownerAccountId
                && (l.Status == ListingStatus.Published || l.Status == ListingStatus.UnderReview || l.Status == ListingStatus.Paused)
                && (!excludeListingId.HasValue || l.Id != excludeListingId.Value))
            .ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<Listing> Items, int Total)> ListPublicAsync(
        string? city,
        string? state,
        Guid? categoryId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = db.Listings.AsNoTracking().Where(l => l.Status == ListingStatus.Published);
        if (!string.IsNullOrWhiteSpace(city))
        {
            var c = city.Trim();
            query = query.Where(l => EF.Functions.ILike(l.City, c));
        }

        if (!string.IsNullOrWhiteSpace(state))
        {
            var uf = state.Trim().ToUpperInvariant();
            query = query.Where(l => l.State == uf);
        }

        if (categoryId is { } catId)
        {
            query = query.Where(l => l.CategoryId == catId || l.RootCategoryId == catId);
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(l => l.PublishedAt)
            .ThenByDescending(l => l.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<IReadOnlyList<Listing>> ListExpiringBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        await db.Listings
            .Where(l => l.Status == ListingStatus.Published && l.ExpiresAt != null && l.ExpiresAt <= cutoff && l.ExpiringNotifiedAt == null)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Listing>> ListExpiredBeforeAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.Listings
            .Where(l => (l.Status == ListingStatus.Published || l.Status == ListingStatus.Paused) && l.ExpiresAt != null && l.ExpiresAt <= now)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Listing>> ListAllPublishedAsync(CancellationToken cancellationToken) =>
        await db.Listings.AsNoTracking()
            .Where(l => l.Status == ListingStatus.Published)
            .ToListAsync(cancellationToken);

    public Task<bool> AnyInCategoriesAsync(IReadOnlyCollection<Guid> categoryIds, CancellationToken cancellationToken) =>
        db.Listings.AnyAsync(l => l.Status != ListingStatus.Removed && categoryIds.Contains(l.CategoryId), cancellationToken);

    public void Add(Listing listing) => db.Listings.Add(listing);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

/// <summary>Implementação padrão da porta de moderação até o módulo <c>trust</c> entrar na Etapa 19.</summary>
internal sealed class DefaultListingModerationGate : IListingModerationGate
{
    public Task<ListingModerationDecision> EvaluateAsync(ListingModerationInput input, CancellationToken cancellationToken) =>
        Task.FromResult(new ListingModerationDecision(ListingModerationOutcome.Approved));
}

/// <summary>Impede exclusão física de categorias com anúncios (RN-TAX-05).</summary>
internal sealed class ListingsCategoryUsage(IListingsStore store) : ICategoryUsage
{
    public Task<bool> IsInUseAsync(IReadOnlyCollection<Guid> categoryIds, CancellationToken cancellationToken) =>
        store.AnyInCategoriesAsync(categoryIds, cancellationToken);
}

internal sealed class ListingsSearchSource(IListingsStore store) : IListingsSearchSource
{
    public async Task<ListingSearchSnapshot?> GetPublishedListingAsync(Guid listingId, CancellationToken cancellationToken)
    {
        var l = await store.GetByIdAsync(listingId, cancellationToken);
        return l is { Status: ListingStatus.Published } ? ToSnapshot(l) : null;
    }

    public async Task<IReadOnlyList<ListingSearchSnapshot>> ListPublishedListingsAsync(CancellationToken cancellationToken) =>
        (await store.ListAllPublishedAsync(cancellationToken)).Select(ToSnapshot).ToList();

    private static ListingSearchSnapshot ToSnapshot(Listing l) => new(
        l.Id,
        l.OwnerAccountId,
        l.CategoryId,
        l.Title,
        l.Slug,
        l.Description,
        l.PriceCents,
        ListingMap.ConditionName(l.Condition),
        l.City,
        l.State,
        l.District,
        l.ApproxLatitude,
        l.ApproxLongitude,
        l.Photos.OrderBy(p => p.Position).FirstOrDefault() is { } cover ? FileUrls.Public(cover.ThumbKey) : null,
        l.Attributes,
        l.PublishedAt ?? l.CreatedAt);
}

/// <summary>Rotina periódica de aviso (3 dias antes) e expiração de anúncios após 60 dias (RN-CLS-02).</summary>
internal sealed class ListingExpirationJob(IServiceScopeFactory scopes, ILogger<ListingExpirationJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new ProcessListingExpirationsCommand(), stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Falha na rotina de validade de anúncios");
            }
        }
    }
}
