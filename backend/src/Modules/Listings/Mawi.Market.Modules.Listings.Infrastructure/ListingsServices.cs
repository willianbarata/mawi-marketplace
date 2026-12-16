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

/// <summary>Permite ao módulo <c>trust</c> consultar mediana de preços, vendas PF e aplicar decisões da fila humana (SPEC-TNS-001).</summary>
internal sealed class ListingsModerationCallback(
    ListingsDbContext db,
    ListingsOptions options,
    Mawi.Market.Application.Events.IEventBus bus,
    Mawi.Market.SharedKernel.Time.IClock clock) : IListingModerationCallback
{
    public async Task<ListingModerationSnapshot?> GetListingAsync(Guid listingId, CancellationToken cancellationToken)
    {
        var l = await db.Listings.AsNoTracking().SingleOrDefaultAsync(x => x.Id == listingId, cancellationToken);
        return l is null
            ? null
            : new ListingModerationSnapshot(l.Id, l.OwnerAccountId, l.CategoryId, l.Title, l.Slug, l.PriceCents, l.City, ListingMap.StatusName(l.Status), l.RejectionReason);
    }

    public async Task<IReadOnlyList<long>> GetPublishedPricesInCategoryAsync(Guid categoryId, Guid? excludeListingId, CancellationToken cancellationToken) =>
        await db.Listings.AsNoTracking()
            .Where(l => l.Status == ListingStatus.Published
                && l.CategoryId == categoryId
                && l.PriceCents != null
                && l.PriceCents > 0
                && (!excludeListingId.HasValue || l.Id != excludeListingId.Value))
            .Select(l => l.PriceCents!.Value)
            .ToListAsync(cancellationToken);

    public Task<int> CountOwnerSalesSinceAsync(Guid ownerAccountId, DateTimeOffset since, CancellationToken cancellationToken) =>
        db.Listings.AsNoTracking()
            .CountAsync(l => l.OwnerAccountId == ownerAccountId && l.Status == ListingStatus.Sold && l.UpdatedAt >= since, cancellationToken);

    public async Task<bool> ApplyActionAsync(Guid listingId, ListingModerationAction action, string? reason, CancellationToken cancellationToken)
    {
        var listing = await db.Listings.SingleOrDefaultAsync(l => l.Id == listingId, cancellationToken);
        if (listing is null)
        {
            return false;
        }

        var now = clock.UtcNow;
        switch (action)
        {
            case ListingModerationAction.Approve:
                var pub = listing.ApproveAndPublish(now, options.ValidityDays);
                if (pub.IsFailure)
                {
                    return false;
                }

                bus.Publish(new ListingPublishedIntegrationEvent(listing.Id, listing.OwnerAccountId, listing.CategoryId, listing.Title, listing.City, listing.State));
                break;
            case ListingModerationAction.Reject:
                listing.Reject(reason ?? "Anúncio recusado pela moderação.", now);
                bus.Publish(new ListingRemovedIntegrationEvent(listing.Id, listing.OwnerAccountId, "rejected"));
                break;
            case ListingModerationAction.UnpublishForReview:
                if (listing.Status == ListingStatus.Published)
                {
                    listing.MarkUnderReview(now);
                    bus.Publish(new ListingRemovedIntegrationEvent(listing.Id, listing.OwnerAccountId, "moderation_review"));
                }

                break;
            case ListingModerationAction.Remove:
                listing.Remove(now);
                bus.Publish(new ListingRemovedIntegrationEvent(listing.Id, listing.OwnerAccountId, "moderation_removed"));
                break;
        }

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> MarkSoldToBuyerAsync(Guid listingId, Guid ownerAccountId, Guid buyerAccountId, CancellationToken cancellationToken)
    {
        var listing = await db.Listings.SingleOrDefaultAsync(l => l.Id == listingId && l.OwnerAccountId == ownerAccountId, cancellationToken);
        if (listing is null)
        {
            return false;
        }

        var res = listing.MarkSold(buyerAccountId, clock.UtcNow);
        if (res.IsFailure)
        {
            return false;
        }

        bus.Publish(new ListingRemovedIntegrationEvent(listing.Id, listing.OwnerAccountId, "sold"));
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> ApplyBumpAsync(Guid listingId, Guid ownerAccountId, int renewValidityDays, CancellationToken cancellationToken)
    {
        var listing = await db.Listings.SingleOrDefaultAsync(l => l.Id == listingId && l.OwnerAccountId == ownerAccountId, cancellationToken);
        if (listing is null)
        {
            return false;
        }

        var res = listing.ApplyBump(clock.UtcNow, renewValidityDays > 0 ? renewValidityDays : options.ValidityDays);
        if (res.IsFailure)
        {
            return false;
        }

        bus.Publish(new ListingUpdatedIntegrationEvent(listing.Id, listing.OwnerAccountId));
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> NotifyBoostChangedAsync(Guid listingId, CancellationToken cancellationToken)
    {
        var listing = await db.Listings.AsNoTracking().SingleOrDefaultAsync(l => l.Id == listingId, cancellationToken);
        if (listing is null)
        {
            return false;
        }

        bus.Publish(new ListingUpdatedIntegrationEvent(listing.Id, listing.OwnerAccountId));
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

internal sealed class DefaultListingBoostDirectory : IListingBoostDirectory
{
    public Task<ListingBoostInfo?> GetActiveBoostAsync(Guid listingId, CancellationToken cancellationToken) =>
        Task.FromResult<ListingBoostInfo?>(null);

    public Task<IReadOnlyDictionary<Guid, ListingBoostInfo>> ListActiveBoostsAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, ListingBoostInfo>>(new Dictionary<Guid, ListingBoostInfo>());
}

internal sealed class DefaultProfessionalPlanDirectory : IProfessionalPlanDirectory
{
    public Task<ProfessionalPlanLimits?> GetActivePlanAsync(Guid accountId, CancellationToken cancellationToken) =>
        Task.FromResult<ProfessionalPlanLimits?>(null);
}

/// <summary>Impede exclusão física de categorias com anúncios (RN-TAX-05).</summary>
internal sealed class ListingsCategoryUsage(IListingsStore store) : ICategoryUsage
{
    public Task<bool> IsInUseAsync(IReadOnlyCollection<Guid> categoryIds, CancellationToken cancellationToken) =>
        store.AnyInCategoriesAsync(categoryIds, cancellationToken);
}

internal sealed class ListingsSearchSource(IListingsStore store, IListingBoostDirectory boosts) : IListingsSearchSource
{
    public async Task<ListingSearchSnapshot?> GetPublishedListingAsync(Guid listingId, CancellationToken cancellationToken)
    {
        var l = await store.GetByIdAsync(listingId, cancellationToken);
        if (l is not { Status: ListingStatus.Published })
        {
            return null;
        }

        var boost = await boosts.GetActiveBoostAsync(l.Id, cancellationToken);
        return ToSnapshot(l, boost);
    }

    public async Task<IReadOnlyList<ListingSearchSnapshot>> ListPublishedListingsAsync(CancellationToken cancellationToken)
    {
        var list = await store.ListAllPublishedAsync(cancellationToken);
        var activeBoosts = list.Count > 0
            ? await boosts.ListActiveBoostsAsync(list.Select(l => l.Id).ToList(), cancellationToken)
            : new Dictionary<Guid, ListingBoostInfo>();
        return list.Select(l => ToSnapshot(l, activeBoosts.GetValueOrDefault(l.Id))).ToList();
    }

    private static ListingSearchSnapshot ToSnapshot(Listing l, ListingBoostInfo? boost) => new(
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
        l.PublishedAt ?? l.CreatedAt,
        l.PreviousPriceCents,
        l.AcceptsTrade,
        boost?.BoostRank ?? 0,
        boost?.IsHighlighted ?? false);
}

internal sealed class ListingsEngagementStore(ListingsDbContext db) : IListingsEngagementStore
{
    public Task<ListingFavorite?> GetFavoriteAsync(Guid accountId, Guid listingId, CancellationToken cancellationToken) =>
        db.Favorites.SingleOrDefaultAsync(f => f.AccountId == accountId && f.ListingId == listingId, cancellationToken);

    public async Task<IReadOnlyList<ListingFavorite>> ListFavoritesByAccountAsync(Guid accountId, CancellationToken cancellationToken) =>
        await db.Favorites.AsNoTracking()
            .Where(f => f.AccountId == accountId)
            .OrderByDescending(f => f.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ListingFavorite>> ListFavoritesForListingAsync(Guid listingId, CancellationToken cancellationToken) =>
        await db.Favorites.Where(f => f.ListingId == listingId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Listing>> ListListingsByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Listings.AsNoTracking().Where(l => ids.Contains(l.Id)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<SavedSearchAlert>> ListAlertsByAccountAsync(Guid accountId, CancellationToken cancellationToken) =>
        await db.SavedSearchAlerts.AsNoTracking()
            .Where(a => a.AccountId == accountId && a.Active)
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<SavedSearchAlert>> ListAllActiveAlertsAsync(CancellationToken cancellationToken) =>
        await db.SavedSearchAlerts.AsNoTracking().Where(a => a.Active).ToListAsync(cancellationToken);

    public Task<SavedSearchAlert?> GetAlertAsync(Guid id, CancellationToken cancellationToken) =>
        db.SavedSearchAlerts.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);

    public Task<bool> HasAlertMatchAsync(Guid alertId, Guid listingId, CancellationToken cancellationToken) =>
        db.SavedSearchMatches.AnyAsync(m => m.AlertId == alertId && m.ListingId == listingId, cancellationToken);

    public void AddFavorite(ListingFavorite favorite) => db.Favorites.Add(favorite);

    public void RemoveFavorite(ListingFavorite favorite) => db.Favorites.Remove(favorite);

    public void AddAlert(SavedSearchAlert alert) => db.SavedSearchAlerts.Add(alert);

    public void RemoveAlert(SavedSearchAlert alert) => db.SavedSearchAlerts.Remove(alert);

    public void AddMatch(SavedSearchMatch match) => db.SavedSearchMatches.Add(match);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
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
