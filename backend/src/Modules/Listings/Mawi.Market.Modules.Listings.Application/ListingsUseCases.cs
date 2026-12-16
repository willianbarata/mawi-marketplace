using System.Security.Cryptography;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Geo.Contracts;
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Listings.Contracts;
using Mawi.Market.Modules.Listings.Domain;
using Mawi.Market.Modules.Taxonomy.Contracts;
using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.Application.Pagination;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace Mawi.Market.Modules.Listings.Application;

public sealed class ListingsOptions
{
    public const string Section = "Listings";

    public int V0MaxPerCategory { get; set; } = 3;

    public int V0MaxTotal { get; set; } = 10;

    public int V1MaxPerCategory { get; set; } = 10;

    public int V1MaxTotal { get; set; } = 30;

    public int ValidityDays { get; set; } = Listing.DefaultValidityDays;

    public int ExpiringWarningDays { get; set; } = 3;

    public int FreeRenewWindowDays { get; set; } = 7;

    public double DuplicateTitleThreshold { get; set; } = 0.85;

    public bool ExpirationJobEnabled { get; set; } = true;
}

public interface IListingsStore
{
    Task<Listing?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<Listing?> GetPublicBySlugAsync(string slug, CancellationToken cancellationToken);

    Task<IReadOnlyList<Listing>> ListByOwnerAsync(Guid ownerAccountId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Listing>> ListActiveByOwnerAsync(Guid ownerAccountId, Guid? excludeListingId, CancellationToken cancellationToken);

    Task<(IReadOnlyList<Listing> Items, int Total)> ListPublicAsync(string? city, string? state, Guid? categoryId, int page, int pageSize, CancellationToken cancellationToken);

    Task<IReadOnlyList<Listing>> ListExpiringBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken);

    Task<IReadOnlyList<Listing>> ListExpiredBeforeAsync(DateTimeOffset now, CancellationToken cancellationToken);

    Task<IReadOnlyList<Listing>> ListAllPublishedAsync(CancellationToken cancellationToken);

    Task<bool> AnyInCategoriesAsync(IReadOnlyCollection<Guid> categoryIds, CancellationToken cancellationToken);

    void Add(Listing listing);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

// ---------- DTOs ----------

public sealed record ListingPhotoDto(Guid Id, string Url, string ThumbUrl, int Position);

public sealed record MyListingDto(
    Guid Id,
    Guid CategoryId,
    string CategoryName,
    string Title,
    string Slug,
    string Description,
    long? PriceCents,
    long? PreviousPriceCents,
    string Condition,
    bool AcceptsTrade,
    IReadOnlyDictionary<string, string> Attributes,
    string City,
    string State,
    string District,
    string Status,
    string? RejectionReason,
    IReadOnlyList<ListingPhotoDto> Photos,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? ExpiresAt,
    int RenewCount,
    bool CanFreeRenew,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record PublicListingCardDto(
    Guid Id,
    Guid CategoryId,
    string CategoryName,
    string Title,
    string Slug,
    long? PriceCents,
    long? PreviousPriceCents,
    string Condition,
    bool AcceptsTrade,
    string City,
    string State,
    string District,
    double? ApproxLatitude,
    double? ApproxLongitude,
    string? CoverThumbUrl,
    DateTimeOffset PublishedAt,
    bool IsHighlighted = false);

public sealed record PublicListingDetailDto(
    Guid Id,
    Guid CategoryId,
    string CategoryName,
    string Title,
    string Slug,
    string Description,
    long? PriceCents,
    long? PreviousPriceCents,
    string Condition,
    bool AcceptsTrade,
    IReadOnlyDictionary<string, string> Attributes,
    string City,
    string State,
    string District,
    double? ApproxLatitude,
    double? ApproxLongitude,
    string? SellerFirstName,
    bool SellerVerifiedV1,
    IReadOnlyList<ListingPhotoDto> Photos,
    DateTimeOffset PublishedAt,
    DateTimeOffset? ExpiresAt,
    bool IsHighlighted = false,
    bool SellerIsProfessional = false);

public sealed record ListingExpirationsResultDto(int Warned, int Expired);

public sealed record ListingInput(
    Guid CategoryId,
    string Title,
    string Description,
    long? PriceCents,
    string Condition,
    bool AcceptsTrade,
    IReadOnlyDictionary<string, string>? Attributes,
    string City,
    string State,
    string District,
    double? Latitude = null,
    double? Longitude = null);

internal static class ListingMap
{
    public const string ClassifiedsVertical = "classifieds";

    public static string StatusName(ListingStatus status) => status switch
    {
        ListingStatus.Draft => "draft",
        ListingStatus.UnderReview => "under_review",
        ListingStatus.Published => "published",
        ListingStatus.Paused => "paused",
        ListingStatus.Sold => "sold",
        ListingStatus.Expired => "expired",
        ListingStatus.Rejected => "rejected",
        ListingStatus.Removed => "removed",
        _ => "draft",
    };

    public static string ConditionName(ListingCondition condition) => condition switch
    {
        ListingCondition.New => "new",
        ListingCondition.LikeNew => "like_new",
        ListingCondition.Used => "used",
        ListingCondition.ForParts => "for_parts",
        ListingCondition.NotApplicable => "not_applicable",
        _ => "used",
    };

    public static ListingCondition? ParseCondition(string? raw) => (raw ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "new" => ListingCondition.New,
        "like_new" => ListingCondition.LikeNew,
        "used" => ListingCondition.Used,
        "for_parts" => ListingCondition.ForParts,
        "not_applicable" => ListingCondition.NotApplicable,
        _ => null,
    };

    public static IReadOnlyList<ListingPhotoDto> Photos(Listing l) =>
        l.Photos.OrderBy(p => p.Position)
            .Select(p => new ListingPhotoDto(p.Id, FileUrls.Public(p.Key), FileUrls.Public(p.ThumbKey), p.Position))
            .ToList();

    public static MyListingDto Mine(Listing l, string categoryName, DateTimeOffset now, int renewWindowDays)
    {
        var canFreeRenew = l.RenewCount == 0
            && (l.Status == ListingStatus.Expired
                || (l.Status == ListingStatus.Published && l.ExpiresAt is { } exp && now >= exp.AddDays(-renewWindowDays)));

        return new MyListingDto(
            l.Id,
            l.CategoryId,
            categoryName,
            l.Title,
            l.Slug,
            l.Description,
            l.PriceCents,
            l.PreviousPriceCents,
            ConditionName(l.Condition),
            l.AcceptsTrade,
            l.Attributes,
            l.City,
            l.State,
            l.District,
            StatusName(l.Status),
            l.RejectionReason,
            Photos(l),
            l.PublishedAt,
            l.ExpiresAt,
            l.RenewCount,
            canFreeRenew,
            l.CreatedAt,
            l.UpdatedAt);
    }

    public static PublicListingCardDto Card(Listing l, string categoryName, bool isHighlighted = false) => new(
        l.Id,
        l.CategoryId,
        categoryName,
        l.Title,
        l.Slug,
        l.PriceCents,
        l.PreviousPriceCents,
        ConditionName(l.Condition),
        l.AcceptsTrade,
        l.City,
        l.State,
        l.District,
        l.ApproxLatitude,
        l.ApproxLongitude,
        l.Photos.OrderBy(p => p.Position).FirstOrDefault() is { } cover ? FileUrls.Public(cover.ThumbKey) : null,
        l.PublishedAt ?? l.CreatedAt,
        isHighlighted);

    public static PublicListingDetailDto Detail(Listing l, string categoryName, string? sellerName, bool verifiedV1, bool isHighlighted = false, bool sellerIsProfessional = false)
    {
        var firstName = string.IsNullOrWhiteSpace(sellerName)
            ? null
            : sellerName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return new PublicListingDetailDto(
            l.Id,
            l.CategoryId,
            categoryName,
            l.Title,
            l.Slug,
            l.Description,
            l.PriceCents,
            l.PreviousPriceCents,
            ConditionName(l.Condition),
            l.AcceptsTrade,
            l.Attributes,
            l.City,
            l.State,
            l.District,
            l.ApproxLatitude,
            l.ApproxLongitude,
            firstName,
            verifiedV1,
            Photos(l),
            l.PublishedAt ?? l.CreatedAt,
            l.ExpiresAt,
            isHighlighted,
            sellerIsProfessional);
    }
}

/// <summary>Regras compartilhadas de publicação/reanálise (RN-CLS-03/04/05/07).</summary>
internal sealed class ListingRules(
    IListingsStore store,
    ICategoryDirectory categories,
    ICityDirectory cities,
    IAccountDirectory accounts,
    IListingModerationGate moderation,
    IProfessionalPlanDirectory proPlans,
    ListingsOptions options)
{
    public async Task<Result<CategoryRef>> ValidateCategoryAsync(Guid categoryId, CancellationToken ct)
    {
        var cat = await categories.GetAsync(categoryId, ct);
        if (cat is null || cat.Hidden || !string.Equals(cat.Vertical, ListingMap.ClassifiedsVertical, StringComparison.OrdinalIgnoreCase))
        {
            return ListingsErrors.CategoryInvalid;
        }

        if (cat.Rules.Prohibited)
        {
            return ListingsErrors.CategoryProhibited;
        }

        return cat;
    }

    public async Task<Result<CityRef>> ValidateCityAsync(string city, string state, CancellationToken ct)
    {
        var found = await cities.FindByNameAsync(city?.Trim() ?? string.Empty, state?.Trim().ToUpperInvariant() ?? string.Empty, ct);
        if (found is null)
        {
            return ListingsErrors.CityNotServed;
        }

        return found;
    }

    public static bool AttributesSatisfied(IReadOnlyDictionary<string, string> values, CategoryRef category)
    {
        foreach (var attr in category.Attributes)
        {
            var has = values.TryGetValue(attr.Key, out var raw) && !string.IsNullOrWhiteSpace(raw);
            if (attr.Required && !has)
            {
                return false;
            }

            if (has && attr.Type == "list" && attr.Options.Count > 0 && !attr.Options.Contains(raw!.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }

            if (has && attr.Type == "number" && !decimal.TryParse(raw!.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out _))
            {
                return false;
            }
        }

        return true;
    }

    public async Task<Result> CheckLimitsAndDuplicatesAsync(Listing listing, CancellationToken ct)
    {
        var others = await store.ListActiveByOwnerAsync(listing.OwnerAccountId, listing.Id, ct);

        // RN-CLS-03 / SPEC-ADS-001 (R7): limites por nível V0/V1 ou Plano Profissional.
        var proPlan = await proPlans.GetActivePlanAsync(listing.OwnerAccountId, ct);
        int maxCat;
        int maxTotal;
        if (proPlan is { IsActive: true })
        {
            maxCat = proPlan.MaxPerCategory;
            maxTotal = proPlan.MaxTotal;
        }
        else
        {
            var isV1 = await accounts.HasValidCpfAsync(listing.OwnerAccountId, ct);
            maxCat = isV1 ? options.V1MaxPerCategory : options.V0MaxPerCategory;
            maxTotal = isV1 ? options.V1MaxTotal : options.V0MaxTotal;
        }

        var activeInCategory = others.Count(o => o.RootCategoryId == listing.RootCategoryId);
        if (activeInCategory >= maxCat || others.Count >= maxTotal)
        {
            return ListingsErrors.ActiveLimitReached;
        }

        // RN-CLS-04: duplicata por hash de foto ou título muito parecido na mesma categoria.
        var myHashes = listing.Photos.Select(p => p.ContentHash).ToHashSet(StringComparer.Ordinal);
        foreach (var other in others)
        {
            if (myHashes.Count > 0 && other.Photos.Any(p => myHashes.Contains(p.ContentHash)))
            {
                return ListingsErrors.DuplicateDetected;
            }

            if (other.CategoryId == listing.CategoryId
                && ListingTextSimilarity.Jaccard(listing.Title, other.Title) >= options.DuplicateTitleThreshold)
            {
                return ListingsErrors.DuplicateDetected;
            }
        }

        return Result.Success();
    }

    public async Task<Result<ListingModerationDecision>> RunPublicationFlowAsync(Listing listing, CategoryRef category, DateTimeOffset now, CancellationToken ct)
    {
        if (listing.Photos.Count == 0)
        {
            return ListingsErrors.PhotoRequiredToPublish;
        }

        if (!AttributesSatisfied(listing.Attributes, category))
        {
            return ListingsErrors.AttributesMissing;
        }

        var others = await store.ListActiveByOwnerAsync(listing.OwnerAccountId, listing.Id, ct);
        var check = await CheckLimitsAndDuplicatesAsync(listing, ct);
        if (check.IsFailure)
        {
            return check.Error;
        }

        var decision = await moderation.EvaluateAsync(
            new ListingModerationInput(
                listing.Id,
                listing.OwnerAccountId,
                listing.CategoryId,
                listing.Title,
                listing.Description,
                listing.PriceCents,
                listing.Photos.Select(p => p.ContentHash).ToList(),
                listing.City,
                others.Count),
            ct);

        if (decision.Outcome == ListingModerationOutcome.Blocked)
        {
            return Error.Conflict(
                decision.ErrorCode ?? "trust.publication_blocked",
                decision.Reason ?? "Publicação bloqueada pelas regras de confiança e segurança.");
        }

        var moved = listing.MarkUnderReview(now);
        if (moved.IsFailure)
        {
            return moved.Error;
        }

        switch (decision.Outcome)
        {
            case ListingModerationOutcome.Approved:
                var pub = listing.ApproveAndPublish(now, options.ValidityDays);
                if (pub.IsFailure)
                {
                    return pub.Error;
                }

                break;
            case ListingModerationOutcome.Rejected:
                listing.Reject(decision.Reason ?? "Anúncio recusado na moderação.", now);
                break;
            case ListingModerationOutcome.PendingReview:
                // Mantém em UnderReview aguardando fila humana (Etapa 19).
                break;
        }

        return decision;
    }

    public async Task<Dictionary<Guid, string>> CategoryNamesAsync(CancellationToken ct) =>
        (await categories.ListByVerticalAsync(ListingMap.ClassifiedsVertical, ct)).ToDictionary(c => c.Id, c => c.Name);
}

// ---------- Consultas públicas ----------

public sealed record ListPublicListingsQuery(string? City, string? State, Guid? CategoryId, int Page = 1, int PageSize = 20)
    : IQuery<PagedResult<PublicListingCardDto>>;

internal sealed class ListPublicListingsHandler(IListingsStore store, ListingRules rules, IListingBoostDirectory boosts)
    : IQueryHandler<ListPublicListingsQuery, PagedResult<PublicListingCardDto>>
{
    public async Task<Result<PagedResult<PublicListingCardDto>>> Handle(ListPublicListingsQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize <= 0 ? 20 : request.PageSize, 1, 50);
        var (items, total) = await store.ListPublicAsync(request.City, request.State, request.CategoryId, page, size, cancellationToken);
        var names = await rules.CategoryNamesAsync(cancellationToken);
        var activeBoosts = items.Count > 0
            ? await boosts.ListActiveBoostsAsync(items.Select(i => i.Id).ToList(), cancellationToken)
            : new Dictionary<Guid, ListingBoostInfo>();
        var cards = items
            .Select(l =>
            {
                activeBoosts.TryGetValue(l.Id, out var boost);
                return (Listing: l, BoostRank: boost?.BoostRank ?? 0, IsHighlighted: boost?.IsHighlighted ?? false);
            })
            .OrderByDescending(x => x.BoostRank)
            .ThenByDescending(x => x.Listing.PublishedAt ?? x.Listing.CreatedAt)
            .Select(x => ListingMap.Card(x.Listing, names.GetValueOrDefault(x.Listing.CategoryId, string.Empty), x.IsHighlighted))
            .ToList();
        return new PagedResult<PublicListingCardDto>(cards, total, page, size);
    }
}

public sealed record GetPublicListingQuery(string Slug) : IQuery<PublicListingDetailDto>;

internal sealed class GetPublicListingHandler(
    IListingsStore store,
    ListingRules rules,
    IAccountDirectory accounts,
    IListingBoostDirectory boosts,
    IProfessionalPlanDirectory proPlans)
    : IQueryHandler<GetPublicListingQuery, PublicListingDetailDto>
{
    public async Task<Result<PublicListingDetailDto>> Handle(GetPublicListingQuery request, CancellationToken cancellationToken)
    {
        var listing = await store.GetPublicBySlugAsync(request.Slug?.Trim() ?? string.Empty, cancellationToken);
        if (listing is null)
        {
            return ListingsErrors.NotFound;
        }

        var names = await rules.CategoryNamesAsync(cancellationToken);
        var summaries = await accounts.GetSummariesAsync([listing.OwnerAccountId], cancellationToken);
        var sellerName = summaries.FirstOrDefault()?.Name;
        var v1 = await accounts.HasValidCpfAsync(listing.OwnerAccountId, cancellationToken);
        var boost = await boosts.GetActiveBoostAsync(listing.Id, cancellationToken);
        var pro = await proPlans.GetActivePlanAsync(listing.OwnerAccountId, cancellationToken);
        return ListingMap.Detail(
            listing,
            names.GetValueOrDefault(listing.CategoryId, string.Empty),
            sellerName,
            v1,
            boost?.IsHighlighted ?? false,
            pro?.IsActive ?? false);
    }
}

// ---------- Meus anúncios (/api/v1/me/listings) ----------

public sealed record ListMyListingsQuery : IQuery<IReadOnlyList<MyListingDto>>;

internal sealed class ListMyListingsHandler(IListingsStore store, ICurrentUser user, ListingRules rules, ListingsOptions options, IClock clock)
    : IQueryHandler<ListMyListingsQuery, IReadOnlyList<MyListingDto>>
{
    public async Task<Result<IReadOnlyList<MyListingDto>>> Handle(ListMyListingsQuery request, CancellationToken cancellationToken)
    {
        var list = await store.ListByOwnerAsync(user.UserId!.Value, cancellationToken);
        var names = await rules.CategoryNamesAsync(cancellationToken);
        var now = clock.UtcNow;
        return list.Select(l => ListingMap.Mine(l, names.GetValueOrDefault(l.CategoryId, string.Empty), now, options.FreeRenewWindowDays)).ToList();
    }
}

public sealed record GetMyListingQuery(Guid Id) : IQuery<MyListingDto>;

internal sealed class GetMyListingHandler(IListingsStore store, ICurrentUser user, ListingRules rules, ListingsOptions options, IClock clock)
    : IQueryHandler<GetMyListingQuery, MyListingDto>
{
    public async Task<Result<MyListingDto>> Handle(GetMyListingQuery request, CancellationToken cancellationToken)
    {
        var listing = await store.GetByIdAsync(request.Id, cancellationToken);
        if (listing is null || listing.OwnerAccountId != user.UserId || listing.Status == ListingStatus.Removed)
        {
            return ListingsErrors.NotFound;
        }

        var names = await rules.CategoryNamesAsync(cancellationToken);
        return ListingMap.Mine(listing, names.GetValueOrDefault(listing.CategoryId, string.Empty), clock.UtcNow, options.FreeRenewWindowDays);
    }
}

public sealed record CreateListingCommand(ListingInput Input) : ICommand<MyListingDto>;

internal sealed class CreateListingHandler(
    IListingsStore store,
    ICurrentUser user,
    ListingRules rules,
    ListingsOptions options,
    IClock clock)
    : ICommandHandler<CreateListingCommand, MyListingDto>
{
    public async Task<Result<MyListingDto>> Handle(CreateListingCommand request, CancellationToken cancellationToken)
    {
        var cond = ListingMap.ParseCondition(request.Input.Condition);
        if (cond is null)
        {
            return ListingsErrors.ConditionInvalid;
        }

        var cat = await rules.ValidateCategoryAsync(request.Input.CategoryId, cancellationToken);
        if (cat.IsFailure)
        {
            return cat.Error;
        }

        var city = await rules.ValidateCityAsync(request.Input.City, request.Input.State, cancellationToken);
        if (city.IsFailure)
        {
            return city.Error;
        }

        var now = clock.UtcNow;
        var draft = new ListingDraft(
            cat.Value.Id,
            cat.Value.RootId ?? cat.Value.Id,
            request.Input.Title,
            request.Input.Description,
            request.Input.PriceCents,
            cond.Value,
            request.Input.AcceptsTrade,
            request.Input.Attributes,
            city.Value.Name,
            city.Value.State,
            request.Input.District,
            request.Input.Latitude,
            request.Input.Longitude);

        var created = Listing.CreateDraft(user.UserId!.Value, draft, now);
        if (created.IsFailure)
        {
            return created.Error;
        }

        store.Add(created.Value);
        await store.SaveChangesAsync(cancellationToken);
        return ListingMap.Mine(created.Value, cat.Value.Name, now, options.FreeRenewWindowDays);
    }
}

public sealed record UpdateListingCommand(Guid Id, ListingInput Input) : ICommand<MyListingDto>;

internal sealed class UpdateListingHandler(
    IListingsStore store,
    ICurrentUser user,
    ListingRules rules,
    ListingsOptions options,
    IEventBus bus,
    IClock clock)
    : ICommandHandler<UpdateListingCommand, MyListingDto>
{
    public async Task<Result<MyListingDto>> Handle(UpdateListingCommand request, CancellationToken cancellationToken)
    {
        var listing = await store.GetByIdAsync(request.Id, cancellationToken);
        if (listing is null || listing.OwnerAccountId != user.UserId || listing.Status == ListingStatus.Removed)
        {
            return ListingsErrors.NotFound;
        }

        var cond = ListingMap.ParseCondition(request.Input.Condition);
        if (cond is null)
        {
            return ListingsErrors.ConditionInvalid;
        }

        var cat = await rules.ValidateCategoryAsync(request.Input.CategoryId, cancellationToken);
        if (cat.IsFailure)
        {
            return cat.Error;
        }

        var city = await rules.ValidateCityAsync(request.Input.City, request.Input.State, cancellationToken);
        if (city.IsFailure)
        {
            return city.Error;
        }

        var wasPublished = listing.Status == ListingStatus.Published;
        var now = clock.UtcNow;
        var draft = new ListingDraft(
            cat.Value.Id,
            cat.Value.RootId ?? cat.Value.Id,
            request.Input.Title,
            request.Input.Description,
            request.Input.PriceCents,
            cond.Value,
            request.Input.AcceptsTrade,
            request.Input.Attributes,
            city.Value.Name,
            city.Value.State,
            request.Input.District,
            request.Input.Latitude,
            request.Input.Longitude);

        var updated = listing.Update(draft, now);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        var (titleChanged, priceDropped, oldPrice) = updated.Value;
        // RN-CLS-05: editar título em anúncio publicado reenvia pela análise automática.
        if (wasPublished && titleChanged)
        {
            var recheck = await rules.RunPublicationFlowAsync(listing, cat.Value, now, cancellationToken);
            if (recheck.IsFailure)
            {
                return recheck.Error;
            }
        }
        else if (wasPublished && !ListingRules.AttributesSatisfied(listing.Attributes, cat.Value))
        {
            return ListingsErrors.AttributesMissing;
        }

        if (priceDropped && oldPrice.HasValue && listing.PriceCents.HasValue)
        {
            bus.Publish(new ListingPriceDroppedIntegrationEvent(listing.Id, listing.OwnerAccountId, listing.Title, oldPrice.Value, listing.PriceCents.Value));
        }

        if (listing.Status == ListingStatus.Published)
        {
            bus.Publish(new ListingUpdatedIntegrationEvent(listing.Id, listing.OwnerAccountId));
        }
        else if (wasPublished)
        {
            bus.Publish(new ListingRemovedIntegrationEvent(listing.Id, listing.OwnerAccountId, ListingMap.StatusName(listing.Status)));
        }

        await store.SaveChangesAsync(cancellationToken);
        return ListingMap.Mine(listing, cat.Value.Name, now, options.FreeRenewWindowDays);
    }
}

public sealed record UploadListingPhotoCommand(Guid Id, byte[] Bytes) : ICommand<MyListingDto>;

internal sealed class UploadListingPhotoHandler(
    IListingsStore store,
    ICurrentUser user,
    ListingRules rules,
    ListingsOptions options,
    IFileStorage files,
    IImageProcessor images,
    IEventBus bus,
    IClock clock)
    : ICommandHandler<UploadListingPhotoCommand, MyListingDto>
{
    public async Task<Result<MyListingDto>> Handle(UploadListingPhotoCommand request, CancellationToken cancellationToken)
    {
        var listing = await store.GetByIdAsync(request.Id, cancellationToken);
        if (listing is null || listing.OwnerAccountId != user.UserId || listing.Status == ListingStatus.Removed)
        {
            return ListingsErrors.NotFound;
        }

        if (listing.Photos.Count >= Listing.MaxPhotos)
        {
            return ListingsErrors.PhotosLimit;
        }

        var processed = request.Bytes is not null && request.Bytes.Length > 0 && request.Bytes.Length <= FileKinds.MaxImageBytes
            ? images.Process(request.Bytes, 400)
            : null;
        if (processed is null)
        {
            return ListingsErrors.PhotoInvalid;
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(processed.Original));
        var photoId = Ids.New();
        var ext = processed.ContentType switch { "image/png" => "png", "image/webp" => "webp", _ => "jpg" };
        var key = $"public/listings/{listing.OwnerAccountId:N}/{listing.Id:N}/{photoId:N}.{ext}";
        var thumbKey = $"public/listings/{listing.OwnerAccountId:N}/{listing.Id:N}/{photoId:N}_thumb.jpg";

        var now = clock.UtcNow;
        var added = listing.AddPhoto(new ListingPhoto(photoId, key, thumbKey, hash, listing.Photos.Count), now);
        if (added.IsFailure)
        {
            return added.Error;
        }

        var wasPublished = listing.Status == ListingStatus.Published;
        var cat = await rules.ValidateCategoryAsync(listing.CategoryId, cancellationToken);
        if (wasPublished && cat.IsSuccess)
        {
            // RN-CLS-05: editar/adicionar foto em anúncio publicado volta pela análise automática (e checagem de duplicata por hash!).
            var recheck = await rules.RunPublicationFlowAsync(listing, cat.Value, now, cancellationToken);
            if (recheck.IsFailure)
            {
                return recheck.Error;
            }
        }

        await files.PutAsync(key, new MemoryStream(processed.Original), processed.ContentType, cancellationToken);
        await files.PutAsync(thumbKey, new MemoryStream(processed.Thumbnail), "image/jpeg", cancellationToken);

        if (listing.Status == ListingStatus.Published)
        {
            bus.Publish(new ListingUpdatedIntegrationEvent(listing.Id, listing.OwnerAccountId));
        }

        await store.SaveChangesAsync(cancellationToken);
        var names = await rules.CategoryNamesAsync(cancellationToken);
        return ListingMap.Mine(listing, names.GetValueOrDefault(listing.CategoryId, string.Empty), now, options.FreeRenewWindowDays);
    }
}

public sealed record DeleteListingPhotoCommand(Guid Id, Guid PhotoId) : ICommand<MyListingDto>;

internal sealed class DeleteListingPhotoHandler(
    IListingsStore store,
    ICurrentUser user,
    ListingRules rules,
    ListingsOptions options,
    IFileStorage files,
    IClock clock)
    : ICommandHandler<DeleteListingPhotoCommand, MyListingDto>
{
    public async Task<Result<MyListingDto>> Handle(DeleteListingPhotoCommand request, CancellationToken cancellationToken)
    {
        var listing = await store.GetByIdAsync(request.Id, cancellationToken);
        if (listing is null || listing.OwnerAccountId != user.UserId || listing.Status == ListingStatus.Removed)
        {
            return ListingsErrors.NotFound;
        }

        var now = clock.UtcNow;
        var removed = listing.RemovePhoto(request.PhotoId, now);
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        await store.SaveChangesAsync(cancellationToken);
        await files.DeleteAsync(removed.Value.Key, cancellationToken);
        await files.DeleteAsync(removed.Value.ThumbKey, cancellationToken);

        var names = await rules.CategoryNamesAsync(cancellationToken);
        return ListingMap.Mine(listing, names.GetValueOrDefault(listing.CategoryId, string.Empty), now, options.FreeRenewWindowDays);
    }
}

public sealed record ReorderListingPhotosCommand(Guid Id, IReadOnlyList<Guid> PhotoIds) : ICommand<MyListingDto>;

internal sealed class ReorderListingPhotosHandler(
    IListingsStore store,
    ICurrentUser user,
    ListingRules rules,
    ListingsOptions options,
    IClock clock)
    : ICommandHandler<ReorderListingPhotosCommand, MyListingDto>
{
    public async Task<Result<MyListingDto>> Handle(ReorderListingPhotosCommand request, CancellationToken cancellationToken)
    {
        var listing = await store.GetByIdAsync(request.Id, cancellationToken);
        if (listing is null || listing.OwnerAccountId != user.UserId || listing.Status == ListingStatus.Removed)
        {
            return ListingsErrors.NotFound;
        }

        var now = clock.UtcNow;
        var res = listing.ReorderPhotos(request.PhotoIds, now);
        if (res.IsFailure)
        {
            return res.Error;
        }

        await store.SaveChangesAsync(cancellationToken);
        var names = await rules.CategoryNamesAsync(cancellationToken);
        return ListingMap.Mine(listing, names.GetValueOrDefault(listing.CategoryId, string.Empty), now, options.FreeRenewWindowDays);
    }
}

public sealed record PublishListingCommand(Guid Id) : ICommand<MyListingDto>;

internal sealed class PublishListingHandler(
    IListingsStore store,
    ICurrentUser user,
    ListingRules rules,
    ListingsOptions options,
    IEventBus bus,
    IAuditTrail audit,
    IClock clock)
    : ICommandHandler<PublishListingCommand, MyListingDto>
{
    public async Task<Result<MyListingDto>> Handle(PublishListingCommand request, CancellationToken cancellationToken)
    {
        var listing = await store.GetByIdAsync(request.Id, cancellationToken);
        if (listing is null || listing.OwnerAccountId != user.UserId || listing.Status == ListingStatus.Removed)
        {
            return ListingsErrors.NotFound;
        }

        var cat = await rules.ValidateCategoryAsync(listing.CategoryId, cancellationToken);
        if (cat.IsFailure)
        {
            return cat.Error;
        }

        var now = clock.UtcNow;
        var res = await rules.RunPublicationFlowAsync(listing, cat.Value, now, cancellationToken);
        if (res.IsFailure)
        {
            return res.Error;
        }

        if (listing.Status == ListingStatus.Published)
        {
            bus.Publish(new ListingPublishedIntegrationEvent(listing.Id, listing.OwnerAccountId, listing.CategoryId, listing.Title, listing.City, listing.State));
            audit.Record(new AuditChange(null, "listing", listing.Id, "listing.published", null, new Dictionary<string, string?> { ["title"] = listing.Title, ["category"] = cat.Value.Name }));
        }

        await store.SaveChangesAsync(cancellationToken);
        return ListingMap.Mine(listing, cat.Value.Name, now, options.FreeRenewWindowDays);
    }
}

public sealed record PauseListingCommand(Guid Id) : ICommand<MyListingDto>;

internal sealed class PauseListingHandler(IListingsStore store, ICurrentUser user, ListingRules rules, ListingsOptions options, IEventBus bus, IClock clock)
    : ICommandHandler<PauseListingCommand, MyListingDto>
{
    public async Task<Result<MyListingDto>> Handle(PauseListingCommand request, CancellationToken cancellationToken)
    {
        var listing = await store.GetByIdAsync(request.Id, cancellationToken);
        if (listing is null || listing.OwnerAccountId != user.UserId)
        {
            return ListingsErrors.NotFound;
        }

        var now = clock.UtcNow;
        var res = listing.Pause(now);
        if (res.IsFailure)
        {
            return res.Error;
        }

        bus.Publish(new ListingRemovedIntegrationEvent(listing.Id, listing.OwnerAccountId, "paused"));
        await store.SaveChangesAsync(cancellationToken);
        var names = await rules.CategoryNamesAsync(cancellationToken);
        return ListingMap.Mine(listing, names.GetValueOrDefault(listing.CategoryId, string.Empty), now, options.FreeRenewWindowDays);
    }
}

public sealed record ResumeListingCommand(Guid Id) : ICommand<MyListingDto>;

internal sealed class ResumeListingHandler(IListingsStore store, ICurrentUser user, ListingRules rules, ListingsOptions options, IEventBus bus, IClock clock)
    : ICommandHandler<ResumeListingCommand, MyListingDto>
{
    public async Task<Result<MyListingDto>> Handle(ResumeListingCommand request, CancellationToken cancellationToken)
    {
        var listing = await store.GetByIdAsync(request.Id, cancellationToken);
        if (listing is null || listing.OwnerAccountId != user.UserId)
        {
            return ListingsErrors.NotFound;
        }

        var now = clock.UtcNow;
        var res = listing.Resume(now);
        if (res.IsFailure)
        {
            return res.Error;
        }

        bus.Publish(new ListingPublishedIntegrationEvent(listing.Id, listing.OwnerAccountId, listing.CategoryId, listing.Title, listing.City, listing.State));
        await store.SaveChangesAsync(cancellationToken);
        var names = await rules.CategoryNamesAsync(cancellationToken);
        return ListingMap.Mine(listing, names.GetValueOrDefault(listing.CategoryId, string.Empty), now, options.FreeRenewWindowDays);
    }
}

public sealed record RenewListingCommand(Guid Id) : ICommand<MyListingDto>;

internal sealed class RenewListingHandler(IListingsStore store, ICurrentUser user, ListingRules rules, ListingsOptions options, IEventBus bus, IClock clock)
    : ICommandHandler<RenewListingCommand, MyListingDto>
{
    public async Task<Result<MyListingDto>> Handle(RenewListingCommand request, CancellationToken cancellationToken)
    {
        var listing = await store.GetByIdAsync(request.Id, cancellationToken);
        if (listing is null || listing.OwnerAccountId != user.UserId)
        {
            return ListingsErrors.NotFound;
        }

        var now = clock.UtcNow;
        var res = listing.RenewFree(now, options.ValidityDays, options.FreeRenewWindowDays);
        if (res.IsFailure)
        {
            return res.Error;
        }

        bus.Publish(new ListingPublishedIntegrationEvent(listing.Id, listing.OwnerAccountId, listing.CategoryId, listing.Title, listing.City, listing.State));
        await store.SaveChangesAsync(cancellationToken);
        var names = await rules.CategoryNamesAsync(cancellationToken);
        return ListingMap.Mine(listing, names.GetValueOrDefault(listing.CategoryId, string.Empty), now, options.FreeRenewWindowDays);
    }
}

public sealed record MarkListingSoldCommand(Guid Id, Guid? BuyerAccountId = null) : ICommand<MyListingDto>;

internal sealed class MarkListingSoldHandler(IListingsStore store, ICurrentUser user, ListingRules rules, ListingsOptions options, IEventBus bus, IClock clock)
    : ICommandHandler<MarkListingSoldCommand, MyListingDto>
{
    public async Task<Result<MyListingDto>> Handle(MarkListingSoldCommand request, CancellationToken cancellationToken)
    {
        var listing = await store.GetByIdAsync(request.Id, cancellationToken);
        if (listing is null || listing.OwnerAccountId != user.UserId)
        {
            return ListingsErrors.NotFound;
        }

        var now = clock.UtcNow;
        var res = listing.MarkSold(request.BuyerAccountId, now);
        if (res.IsFailure)
        {
            return res.Error;
        }

        bus.Publish(new ListingRemovedIntegrationEvent(listing.Id, listing.OwnerAccountId, "sold"));
        await store.SaveChangesAsync(cancellationToken);
        var names = await rules.CategoryNamesAsync(cancellationToken);
        return ListingMap.Mine(listing, names.GetValueOrDefault(listing.CategoryId, string.Empty), now, options.FreeRenewWindowDays);
    }
}

public sealed record DeleteListingCommand(Guid Id) : ICommand;

internal sealed class DeleteListingHandler(IListingsStore store, ICurrentUser user, IFileStorage files, IEventBus bus, IAuditTrail audit, IClock clock)
    : ICommandHandler<DeleteListingCommand>
{
    public async Task<Result> Handle(DeleteListingCommand request, CancellationToken cancellationToken)
    {
        var listing = await store.GetByIdAsync(request.Id, cancellationToken);
        if (listing is null || listing.OwnerAccountId != user.UserId || listing.Status == ListingStatus.Removed)
        {
            return ListingsErrors.NotFound;
        }

        var photos = listing.Photos.ToList();
        listing.Remove(clock.UtcNow);
        bus.Publish(new ListingRemovedIntegrationEvent(listing.Id, listing.OwnerAccountId, "removed"));
        audit.Record(new AuditChange(null, "listing", listing.Id, "listing.removed"));
        await store.SaveChangesAsync(cancellationToken);

        foreach (var photo in photos)
        {
            await files.DeleteAsync(photo.Key, cancellationToken);
            await files.DeleteAsync(photo.ThumbKey, cancellationToken);
        }

        return Result.Success();
    }
}

// ---------- Rotina de validade e aviso 3 dias antes (RN-CLS-02) ----------

public sealed record ProcessListingExpirationsCommand : ICommand<ListingExpirationsResultDto>;

internal sealed class ProcessListingExpirationsHandler(
    IListingsStore store,
    ListingsOptions options,
    IEventBus bus,
    IClock clock,
    ILogger<ProcessListingExpirationsHandler> logger)
    : ICommandHandler<ProcessListingExpirationsCommand, ListingExpirationsResultDto>
{
    public async Task<Result<ListingExpirationsResultDto>> Handle(ProcessListingExpirationsCommand request, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var warningCutoff = now.AddDays(options.ExpiringWarningDays);
        var warned = 0;
        foreach (var listing in await store.ListExpiringBeforeAsync(warningCutoff, cancellationToken))
        {
            if (listing.ExpiresAt is { } exp && exp > now)
            {
                listing.MarkExpiringNotified(now);
                bus.Publish(new ListingExpiringSoonIntegrationEvent(listing.Id, listing.OwnerAccountId, listing.Title, exp));
                warned++;
            }
        }

        var expired = 0;
        foreach (var listing in await store.ListExpiredBeforeAsync(now, cancellationToken))
        {
            listing.MarkExpired(now);
            bus.Publish(new ListingRemovedIntegrationEvent(listing.Id, listing.OwnerAccountId, "expired"));
            expired++;
        }

        if (warned > 0 || expired > 0)
        {
            await store.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Validade de anúncios processada: {Warned} avisados, {Expired} expirados", warned, expired);
        }

        return new ListingExpirationsResultDto(warned, expired);
    }
}
