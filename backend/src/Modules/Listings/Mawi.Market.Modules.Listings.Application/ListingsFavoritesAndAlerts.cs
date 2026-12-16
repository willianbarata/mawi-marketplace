using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Listings.Contracts;
using Mawi.Market.Modules.Listings.Domain;
using Mawi.Market.Modules.Notifications.Contracts;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Modules.Listings.Application;

public interface IListingsEngagementStore
{
    Task<ListingFavorite?> GetFavoriteAsync(Guid accountId, Guid listingId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ListingFavorite>> ListFavoritesByAccountAsync(Guid accountId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ListingFavorite>> ListFavoritesForListingAsync(Guid listingId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Listing>> ListListingsByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<IReadOnlyList<SavedSearchAlert>> ListAlertsByAccountAsync(Guid accountId, CancellationToken cancellationToken);

    Task<IReadOnlyList<SavedSearchAlert>> ListAllActiveAlertsAsync(CancellationToken cancellationToken);

    Task<SavedSearchAlert?> GetAlertAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> HasAlertMatchAsync(Guid alertId, Guid listingId, CancellationToken cancellationToken);

    void AddFavorite(ListingFavorite favorite);

    void RemoveFavorite(ListingFavorite favorite);

    void AddAlert(SavedSearchAlert alert);

    void RemoveAlert(SavedSearchAlert alert);

    void AddMatch(SavedSearchMatch match);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public sealed record SavedSearchAlertDto(
    Guid Id,
    string Name,
    string? QueryText,
    Guid? CategoryId,
    string? City,
    string? State,
    long? MinPriceCents,
    long? MaxPriceCents,
    string? Condition,
    DateTimeOffset CreatedAt);

public sealed record CreateSavedSearchAlertInput(
    string Name,
    string? QueryText,
    Guid? CategoryId,
    string? City,
    string? State,
    long? MinPriceCents,
    long? MaxPriceCents,
    string? Condition);

public sealed record ListMyFavoritesQuery : IQuery<IReadOnlyList<PublicListingCardDto>>;

internal sealed class ListMyFavoritesHandler(
    IListingsEngagementStore engagement,
    ListingRules rules,
    ICurrentUser user)
    : IQueryHandler<ListMyFavoritesQuery, IReadOnlyList<PublicListingCardDto>>
{
    public async Task<Result<IReadOnlyList<PublicListingCardDto>>> Handle(ListMyFavoritesQuery request, CancellationToken cancellationToken)
    {
        var favs = await engagement.ListFavoritesByAccountAsync(user.UserId!.Value, cancellationToken);
        if (favs.Count == 0)
        {
            return Array.Empty<PublicListingCardDto>();
        }

        var listings = (await engagement.ListListingsByIdsAsync(favs.Select(f => f.ListingId).ToList(), cancellationToken))
            .Where(l => l.Status == ListingStatus.Published)
            .ToDictionary(l => l.Id);
        var names = await rules.CategoryNamesAsync(cancellationToken);

        return favs
            .Where(f => listings.ContainsKey(f.ListingId))
            .Select(f =>
            {
                var l = listings[f.ListingId];
                return ListingMap.Card(l, names.GetValueOrDefault(l.CategoryId, string.Empty));
            })
            .ToList();
    }
}

public sealed record AddListingFavoriteCommand(Guid ListingId) : ICommand;

internal sealed class AddListingFavoriteHandler(
    IListingsStore listings,
    IListingsEngagementStore engagement,
    ICurrentUser user,
    IClock clock)
    : ICommandHandler<AddListingFavoriteCommand>
{
    public async Task<Result> Handle(AddListingFavoriteCommand request, CancellationToken cancellationToken)
    {
        var listing = await listings.GetByIdAsync(request.ListingId, cancellationToken);
        if (listing is null || listing.Status != ListingStatus.Published)
        {
            return ListingsErrors.NotFound;
        }

        var me = user.UserId!.Value;
        var existing = await engagement.GetFavoriteAsync(me, request.ListingId, cancellationToken);
        if (existing is null)
        {
            engagement.AddFavorite(ListingFavorite.Create(me, request.ListingId, clock.UtcNow));
            await engagement.SaveChangesAsync(cancellationToken);
        }

        return Result.Success();
    }
}

public sealed record RemoveListingFavoriteCommand(Guid ListingId) : ICommand;

internal sealed class RemoveListingFavoriteHandler(IListingsEngagementStore engagement, ICurrentUser user)
    : ICommandHandler<RemoveListingFavoriteCommand>
{
    public async Task<Result> Handle(RemoveListingFavoriteCommand request, CancellationToken cancellationToken)
    {
        var existing = await engagement.GetFavoriteAsync(user.UserId!.Value, request.ListingId, cancellationToken);
        if (existing is not null)
        {
            engagement.RemoveFavorite(existing);
            await engagement.SaveChangesAsync(cancellationToken);
        }

        return Result.Success();
    }
}

public sealed record ListMySavedSearchAlertsQuery : IQuery<IReadOnlyList<SavedSearchAlertDto>>;

internal sealed class ListMySavedSearchAlertsHandler(IListingsEngagementStore engagement, ICurrentUser user)
    : IQueryHandler<ListMySavedSearchAlertsQuery, IReadOnlyList<SavedSearchAlertDto>>
{
    public async Task<Result<IReadOnlyList<SavedSearchAlertDto>>> Handle(ListMySavedSearchAlertsQuery request, CancellationToken cancellationToken) =>
        (await engagement.ListAlertsByAccountAsync(user.UserId!.Value, cancellationToken))
            .Select(a => new SavedSearchAlertDto(a.Id, a.Name, a.QueryText, a.CategoryId, a.City, a.State, a.MinPriceCents, a.MaxPriceCents, a.Condition, a.CreatedAt))
            .ToList();
}

public sealed record CreateSavedSearchAlertCommand(CreateSavedSearchAlertInput Input) : ICommand<SavedSearchAlertDto>;

internal sealed class CreateSavedSearchAlertHandler(
    IListingsEngagementStore engagement,
    ICurrentUser user,
    IClock clock)
    : ICommandHandler<CreateSavedSearchAlertCommand, SavedSearchAlertDto>
{
    public async Task<Result<SavedSearchAlertDto>> Handle(CreateSavedSearchAlertCommand request, CancellationToken cancellationToken)
    {
        var me = user.UserId!.Value;
        var existing = await engagement.ListAlertsByAccountAsync(me, cancellationToken);
        if (existing.Count >= SavedSearchAlert.MaxActivePerAccount)
        {
            return ListingsErrors.AlertsLimitReached;
        }

        var created = SavedSearchAlert.Create(
            me,
            request.Input.Name,
            request.Input.QueryText,
            request.Input.CategoryId,
            request.Input.City,
            request.Input.State,
            request.Input.MinPriceCents,
            request.Input.MaxPriceCents,
            request.Input.Condition,
            clock.UtcNow);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var a = created.Value;
        engagement.AddAlert(a);
        await engagement.SaveChangesAsync(cancellationToken);
        return new SavedSearchAlertDto(a.Id, a.Name, a.QueryText, a.CategoryId, a.City, a.State, a.MinPriceCents, a.MaxPriceCents, a.Condition, a.CreatedAt);
    }
}

public sealed record DeleteSavedSearchAlertCommand(Guid AlertId) : ICommand;

internal sealed class DeleteSavedSearchAlertHandler(IListingsEngagementStore engagement, ICurrentUser user)
    : ICommandHandler<DeleteSavedSearchAlertCommand>
{
    public async Task<Result> Handle(DeleteSavedSearchAlertCommand request, CancellationToken cancellationToken)
    {
        var alert = await engagement.GetAlertAsync(request.AlertId, cancellationToken);
        if (alert is null || alert.AccountId != user.UserId)
        {
            return ListingsErrors.AlertNotFound;
        }

        engagement.RemoveAlert(alert);
        await engagement.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>Notifica favoritos em queda de preço (RN-CLS-05) e alertas de busca salva em novo anúncio (SPEC-CLS-002).</summary>
internal sealed class ListingsAlertEventHandlers(
    IListingsStore listings,
    IListingsEngagementStore engagement,
    IAccountPushNotifier notifier,
    IClock clock)
    : IIntegrationEventHandler<ListingPriceDroppedIntegrationEvent>,
      IIntegrationEventHandler<ListingPublishedIntegrationEvent>
{
    public async Task Handle(ListingPriceDroppedIntegrationEvent e, CancellationToken cancellationToken)
    {
        var favs = await engagement.ListFavoritesForListingAsync(e.ListingId, cancellationToken);
        var updated = false;
        foreach (var fav in favs)
        {
            if (fav.AccountId == e.OwnerAccountId || !fav.ShouldNotifyPriceDrop(e.NewPriceCents))
            {
                continue;
            }

            fav.MarkPriceNotified(e.NewPriceCents);
            updated = true;
            await notifier.NotifyAccountAsync(
                fav.AccountId,
                NotificationTypes.ListingPriceDropped,
                "Preço reduzido nos seus favoritos!",
                $"{e.Title} baixou para R$ {e.NewPriceCents / 100m:N2}.",
                new Dictionary<string, string>
                {
                    ["type"] = NotificationTypes.ListingPriceDropped,
                    ["listingId"] = e.ListingId.ToString(),
                },
                cancellationToken);
        }

        if (updated)
        {
            await engagement.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task Handle(ListingPublishedIntegrationEvent e, CancellationToken cancellationToken)
    {
        var listing = await listings.GetByIdAsync(e.ListingId, cancellationToken);
        if (listing is null || listing.Status != ListingStatus.Published)
        {
            return;
        }

        var condName = ListingMap.ConditionName(listing.Condition);
        var alerts = await engagement.ListAllActiveAlertsAsync(cancellationToken);
        var now = clock.UtcNow;
        var added = false;

        foreach (var alert in alerts)
        {
            if (!alert.Matches(listing, condName))
            {
                continue;
            }

            if (await engagement.HasAlertMatchAsync(alert.Id, listing.Id, cancellationToken))
            {
                continue;
            }

            engagement.AddMatch(SavedSearchMatch.Record(alert.Id, listing.Id, now));
            added = true;
            await notifier.NotifyAccountAsync(
                alert.AccountId,
                NotificationTypes.SavedSearchMatch,
                $"Novo anúncio para '{alert.Name}'",
                listing.PriceCents is { } price
                    ? $"{listing.Title} por R$ {price / 100m:N2} em {listing.City}/{listing.State}."
                    : $"{listing.Title} em {listing.City}/{listing.State}.",
                new Dictionary<string, string>
                {
                    ["type"] = NotificationTypes.SavedSearchMatch,
                    ["listingId"] = listing.Id.ToString(),
                    ["alertId"] = alert.Id.ToString(),
                },
                cancellationToken);
        }

        if (added)
        {
            await engagement.SaveChangesAsync(cancellationToken);
        }
    }
}
