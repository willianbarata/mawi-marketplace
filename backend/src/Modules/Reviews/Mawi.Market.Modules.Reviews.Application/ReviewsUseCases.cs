using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Delivery.Contracts;
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Ordering.Contracts;
using Mawi.Market.Modules.Reviews.Contracts;
using Mawi.Market.Modules.Reviews.Domain;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Modules.Reviews.Application;

public interface IReviewsStore
{
    Task<Review?> FindByOrderAndTargetAsync(Guid orderId, ReviewTarget target, CancellationToken cancellationToken);

    Task<IReadOnlyList<Review>> ListByOrderForCustomerAsync(Guid orderId, Guid customerId, CancellationToken cancellationToken);

    Task<Review?> GetOfAnyAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Avaliação da loja do contexto (filtro global de vendedor).</summary>
    Task<Review?> GetSellerReviewAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<RatingSample>> ListStoreSamplesSinceAsync(Guid sellerId, DateTimeOffset since, CancellationToken cancellationToken);

    Task<StoreRating?> GetStoreRatingAsync(Guid sellerId, CancellationToken cancellationToken);

    Task<(IReadOnlyList<Review> Items, int Total)> ListPublicStoreReviewsAsync(Guid sellerId, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Avaliações da loja do contexto (filtro global de vendedor).</summary>
    Task<(IReadOnlyList<Review> Items, int Total)> ListSellerReviewsAsync(ReviewTarget? target, int page, int pageSize, CancellationToken cancellationToken);

    Task<IReadOnlyList<Review>> ListSellerCourierReviewsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<Review>> ListCourierOwnReviewsAsync(Guid sellerId, Guid courierAccountId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Review>> ListPendingModerationAsync(int take, CancellationToken cancellationToken);

    Task<IReadOnlyList<Review>> ListByAuthorAsync(Guid accountId, CancellationToken cancellationToken);

    void Add(Review review);

    Task UpsertStoreRatingAsync(StoreRating rating, CancellationToken cancellationToken);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public sealed record ReviewDto(
    Guid Id,
    Guid OrderId,
    string Target,
    int Rating,
    IReadOnlyList<string> Tags,
    string? Comment,
    string TextState,
    string? AnswerText,
    DateTimeOffset? AnsweredAt,
    DateTimeOffset SubmittedAt,
    DateTimeOffset? EditedAt,
    bool CanEdit);

public sealed record StoreRatingSummaryDto(decimal? Average, int ReviewCount, bool IsNew);

public sealed record PublicReviewDto(
    Guid Id,
    string? AuthorFirstName,
    int Rating,
    IReadOnlyList<string> Tags,
    string? Comment,
    string? AnswerText,
    DateTimeOffset? AnsweredAt,
    DateTimeOffset SubmittedAt);

public sealed record PublicStoreReviewsDto(
    StoreRatingSummaryDto Summary,
    IReadOnlyList<PublicReviewDto> Items,
    int Page,
    int PageSize,
    int Total);

public sealed record CourierRatingSummaryDto(Guid CourierAccountId, string? CourierName, decimal? Average, int ReviewCount);

public sealed record SellerReviewDto(
    Guid Id,
    Guid OrderId,
    string Target,
    Guid TargetId,
    string? AuthorFirstName,
    int Rating,
    IReadOnlyList<string> Tags,
    string? Comment,
    string TextState,
    string? AnswerText,
    DateTimeOffset? AnsweredAt,
    DateTimeOffset SubmittedAt,
    bool CanAnswer);

public sealed record SellerReviewsPageDto(
    StoreRatingSummaryDto StoreSummary,
    IReadOnlyList<CourierRatingSummaryDto> Couriers,
    IReadOnlyList<SellerReviewDto> Items,
    int Page,
    int PageSize,
    int Total);

public sealed record CourierMyReviewItemDto(Guid Id, int Rating, string? Comment, DateTimeOffset SubmittedAt);

public sealed record CourierMyReviewsDto(decimal? Average, int ReviewCount, IReadOnlyList<CourierMyReviewItemDto> Items);

public sealed record ModerationReviewDto(
    Guid Id,
    Guid SellerId,
    Guid OrderId,
    string Target,
    int Rating,
    string? Comment,
    string? AnswerText,
    string TextState,
    string? ModerationReason,
    DateTimeOffset SubmittedAt);

internal static class ReviewMap
{
    public static ReviewTarget? ParseTarget(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        ReviewTargets.Store => ReviewTarget.Store,
        ReviewTargets.Courier => ReviewTarget.Courier,
        _ => null,
    };

    public static string Target(ReviewTarget t) => t == ReviewTarget.Store ? ReviewTargets.Store : ReviewTargets.Courier;

    public static string TextState(ReviewTextState s) => s switch
    {
        ReviewTextState.Visible => "visible",
        ReviewTextState.InModeration => "in_moderation",
        _ => "removed",
    };

    public static ReviewDto Customer(Review r, DateTimeOffset now) => new(
        r.Id,
        r.OrderId,
        Target(r.Target),
        r.Rating,
        r.Tags,
        r.TextState == ReviewTextState.Removed ? null : r.Comment,
        TextState(r.TextState),
        r.TextState == ReviewTextState.Visible ? r.AnswerText : null,
        r.TextState == ReviewTextState.Visible ? r.AnsweredAt : null,
        r.SubmittedAt,
        r.EditedAt,
        now <= r.SubmittedAt.AddDays(Review.EditWindowDays));

    public static PublicReviewDto Public(Review r) => new(
        r.Id,
        r.AuthorFirstName,
        r.Rating,
        r.Tags,
        r.TextState == ReviewTextState.Visible ? r.Comment : null,
        r.TextState == ReviewTextState.Visible ? r.AnswerText : null,
        r.TextState == ReviewTextState.Visible ? r.AnsweredAt : null,
        r.SubmittedAt);

    public static SellerReviewDto Seller(Review r, bool canEditStore) => new(
        r.Id,
        r.OrderId,
        Target(r.Target),
        r.TargetId,
        // RN-REV-07 / CA-REV-08: avaliação do entregador nunca expõe o nome do consumidor.
        r.Target == ReviewTarget.Courier ? null : r.AuthorFirstName,
        r.Rating,
        r.Tags,
        r.TextState == ReviewTextState.Removed ? null : r.Comment,
        TextState(r.TextState),
        r.AnswerText,
        r.AnsweredAt,
        r.SubmittedAt,
        canEditStore && r.Target == ReviewTarget.Store && r.AnswerText is null);

    public static ModerationReviewDto Moderation(Review r) => new(
        r.Id,
        r.SellerId,
        r.OrderId,
        Target(r.Target),
        r.Rating,
        r.Comment,
        r.AnswerText,
        TextState(r.TextState),
        r.ModerationReason,
        r.SubmittedAt);
}

internal sealed class StoreRatingUpdater(IReviewsStore store, IClock clock)
{
    public async Task RecalculateAsync(Guid sellerId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var samples = await store.ListStoreSamplesSinceAsync(sellerId, now.AddDays(-RatingCalculator.WindowDays), cancellationToken);
        var snapshot = RatingCalculator.Compute(samples, now);
        await store.UpsertStoreRatingAsync(StoreRating.For(sellerId, snapshot, now), cancellationToken);
    }
}

// ---------- Consumidor ----------

public sealed record SubmitReviewCommand(Guid OrderId, string Target, int Rating, IReadOnlyList<string>? Tags, string? Comment)
    : ICommand<ReviewDto>;

internal sealed class SubmitReviewHandler(
    IReviewsStore store,
    IOrderReviews orders,
    IDeliveryReviews deliveries,
    IAccountDirectory accounts,
    ISellerContextSetter scope,
    StoreRatingUpdater updater,
    IEventBus bus,
    ICurrentUser user,
    IClock clock) : ICommandHandler<SubmitReviewCommand, ReviewDto>
{
    public async Task<Result<ReviewDto>> Handle(SubmitReviewCommand request, CancellationToken cancellationToken)
    {
        if (ReviewMap.ParseTarget(request.Target) is not { } target)
        {
            return ReviewErrors.InvalidTarget;
        }

        var customerId = user.UserId!.Value;
        var order = await orders.GetForReviewAsync(request.OrderId, cancellationToken);
        if (order is null || order.CustomerId != customerId || order.Status != OrderStatuses.Delivered || order.DeliveredAt is not { } deliveredAt)
        {
            return ReviewErrors.NotAllowed;
        }

        Guid targetId;
        if (target == ReviewTarget.Store)
        {
            targetId = order.SellerId;
        }
        else
        {
            var courierId = await deliveries.GetCourierAccountIdForOrderAsync(order.OrderId, cancellationToken);
            if (courierId is not { } cid)
            {
                return ReviewErrors.NotAllowed;
            }

            targetId = cid;
        }

        var now = clock.UtcNow;
        scope.SetSeller(order.SellerId);
        var existing = await store.FindByOrderAndTargetAsync(order.OrderId, target, cancellationToken);
        Review review;
        if (existing is not null)
        {
            var edited = existing.Edit(request.Rating, request.Tags, request.Comment, now);
            if (edited.IsFailure)
            {
                return edited.Error;
            }

            review = existing;
        }
        else
        {
            var summary = (await accounts.GetSummariesAsync([customerId], cancellationToken)).FirstOrDefault();
            var created = Review.Submit(
                order.SellerId,
                order.OrderId,
                customerId,
                summary?.Name,
                target,
                targetId,
                request.Rating,
                request.Tags,
                request.Comment,
                deliveredAt,
                now);
            if (created.IsFailure)
            {
                return created.Error;
            }

            review = created.Value;
            store.Add(review);
        }

        bus.Publish(new ReviewSubmittedIntegrationEvent(review.Id, review.OrderId, review.SellerId, ReviewMap.Target(review.Target), review.TargetId, review.Rating));
        await store.SaveChangesAsync(cancellationToken);

        if (target == ReviewTarget.Store)
        {
            await updater.RecalculateAsync(order.SellerId, cancellationToken);
        }

        return ReviewMap.Customer(review, now);
    }
}

public sealed record ListMyOrderReviewsQuery(Guid OrderId) : IQuery<IReadOnlyList<ReviewDto>>;

internal sealed class ListMyOrderReviewsHandler(IReviewsStore store, IOrderReviews orders, ICurrentUser user, IClock clock)
    : IQueryHandler<ListMyOrderReviewsQuery, IReadOnlyList<ReviewDto>>
{
    public async Task<Result<IReadOnlyList<ReviewDto>>> Handle(ListMyOrderReviewsQuery request, CancellationToken cancellationToken)
    {
        var customerId = user.UserId!.Value;
        var order = await orders.GetForReviewAsync(request.OrderId, cancellationToken);
        if (order is null || order.CustomerId != customerId)
        {
            return ReviewErrors.NotFound;
        }

        var now = clock.UtcNow;
        var list = await store.ListByOrderForCustomerAsync(request.OrderId, customerId, cancellationToken);
        return list.Select(r => ReviewMap.Customer(r, now)).ToList();
    }
}

// ---------- Público ----------

public sealed record ListPublicStoreReviewsQuery(string Slug, int Page = 1, int PageSize = 20) : IQuery<PublicStoreReviewsDto>;

internal sealed class ListPublicStoreReviewsHandler(IReviewsStore store, ISellerDirectory sellers)
    : IQueryHandler<ListPublicStoreReviewsQuery, PublicStoreReviewsDto>
{
    public async Task<Result<PublicStoreReviewsDto>> Handle(ListPublicStoreReviewsQuery request, CancellationToken cancellationToken)
    {
        var seller = await sellers.FindVisibleBySlugAsync(request.Slug, cancellationToken);
        if (seller is null)
        {
            return ReviewErrors.NotFound;
        }

        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 50);
        var rating = await store.GetStoreRatingAsync(seller.Id, cancellationToken);
        var count = rating?.ReviewCount ?? 0;
        var isNew = count < RatingCalculator.MinimumForPublicAverage;
        var summary = new StoreRatingSummaryDto(isNew ? null : rating?.Average, count, isNew);

        var (items, total) = await store.ListPublicStoreReviewsAsync(seller.Id, page, pageSize, cancellationToken);
        return new PublicStoreReviewsDto(summary, items.Select(ReviewMap.Public).ToList(), page, pageSize, total);
    }
}

// ---------- Loja (Portal do Parceiro) ----------

public sealed record ListSellerReviewsQuery(string? Target = null, int Page = 1, int PageSize = 20) : IQuery<SellerReviewsPageDto>;

internal sealed class ListSellerReviewsHandler(
    IReviewsStore store,
    ISellerDirectory sellers,
    IAccountDirectory accounts,
    ISellerContext context,
    ICurrentUser user,
    IClock clock) : IQueryHandler<ListSellerReviewsQuery, SellerReviewsPageDto>
{
    private static readonly string[] AllowedRoles =
    [
        SellerRoleNames.Owner,
        SellerRoleNames.Manager,
        SellerRoleNames.Attendant,
        SellerRoleNames.Kitchen,
        SellerRoleNames.Finance,
    ];

    public async Task<Result<SellerReviewsPageDto>> Handle(ListSellerReviewsQuery request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        var role = await sellers.GetRoleAsync(sellerId, user.UserId!.Value, cancellationToken);
        if (role is null || !AllowedRoles.Contains(role))
        {
            return ReviewErrors.RoleForbidden;
        }

        ReviewTarget? filter = null;
        if (!string.IsNullOrWhiteSpace(request.Target))
        {
            filter = ReviewMap.ParseTarget(request.Target);
            if (filter is null)
            {
                return ReviewErrors.InvalidTarget;
            }
        }

        var canEdit = role is SellerRoleNames.Owner or SellerRoleNames.Manager;
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 50);
        var rating = await store.GetStoreRatingAsync(sellerId, cancellationToken);
        var count = rating?.ReviewCount ?? 0;
        var isNew = count < RatingCalculator.MinimumForPublicAverage;
        var storeSummary = new StoreRatingSummaryDto(isNew ? null : rating?.Average, count, isNew);

        var courierReviews = await store.ListSellerCourierReviewsAsync(cancellationToken);
        var courierIds = courierReviews.Select(r => r.TargetId).Distinct().ToList();
        var courierNames = (await accounts.GetSummariesAsync(courierIds, cancellationToken)).ToDictionary(a => a.AccountId, a => a.Name);
        var now = clock.UtcNow;
        var courierSummaries = courierReviews
            .GroupBy(r => r.TargetId)
            .Select(g =>
            {
                var snap = RatingCalculator.Compute(g.Select(r => new RatingSample(r.Rating, r.SubmittedAt)), now);
                var avg = snap.WeightTotal > 0 ? Math.Round(snap.WeightedSum / snap.WeightTotal, 1, MidpointRounding.AwayFromZero) : (decimal?)null;
                return new CourierRatingSummaryDto(g.Key, courierNames.GetValueOrDefault(g.Key), avg, snap.ReviewCount);
            })
            .OrderByDescending(c => c.ReviewCount)
            .ToList();

        var (items, total) = await store.ListSellerReviewsAsync(filter, page, pageSize, cancellationToken);
        return new SellerReviewsPageDto(storeSummary, courierSummaries, items.Select(r => ReviewMap.Seller(r, canEdit)).ToList(), page, pageSize, total);
    }
}

public sealed record AnswerReviewCommand(Guid ReviewId, string Text) : ICommand<SellerReviewDto>;

internal sealed class AnswerReviewHandler(IReviewsStore store, ISellerDirectory sellers, ISellerContext context, ICurrentUser user, IClock clock)
    : ICommandHandler<AnswerReviewCommand, SellerReviewDto>
{
    public async Task<Result<SellerReviewDto>> Handle(AnswerReviewCommand request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        var accountId = user.UserId!.Value;
        // CA-REV-05 / RN-REV-02: só dono ou gerente responde (atendente recebe 403).
        if (!await sellers.CanEditStoreAsync(sellerId, accountId, cancellationToken))
        {
            return ReviewErrors.RoleForbidden;
        }

        var review = await store.GetSellerReviewAsync(request.ReviewId, cancellationToken);
        if (review is null)
        {
            return ReviewErrors.NotFound;
        }

        var answered = review.Answer(accountId, request.Text, clock.UtcNow);
        if (answered.IsFailure)
        {
            return answered.Error;
        }

        await store.SaveChangesAsync(cancellationToken);
        return ReviewMap.Seller(review, canEditStore: true);
    }
}

// ---------- Entregador ----------

public sealed record ListCourierMyReviewsQuery : IQuery<CourierMyReviewsDto>;

internal sealed class ListCourierMyReviewsHandler(IReviewsStore store, ISellerDirectory sellers, ISellerContext context, ICurrentUser user, IClock clock)
    : IQueryHandler<ListCourierMyReviewsQuery, CourierMyReviewsDto>
{
    public async Task<Result<CourierMyReviewsDto>> Handle(ListCourierMyReviewsQuery request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        var accountId = user.UserId!.Value;
        if (await sellers.GetRoleAsync(sellerId, accountId, cancellationToken) != SellerRoleNames.Courier)
        {
            return Error.Forbidden("reviews.courier_only", "Só entregadores da loja consultam a própria média.");
        }

        var reviews = await store.ListCourierOwnReviewsAsync(sellerId, accountId, cancellationToken);
        var snap = RatingCalculator.Compute(reviews.Select(r => new RatingSample(r.Rating, r.SubmittedAt)), clock.UtcNow);
        var avg = snap.WeightTotal > 0 ? Math.Round(snap.WeightedSum / snap.WeightTotal, 1, MidpointRounding.AwayFromZero) : (decimal?)null;
        return new CourierMyReviewsDto(
            avg,
            snap.ReviewCount,
            reviews.Select(r => new CourierMyReviewItemDto(r.Id, r.Rating, r.TextState == ReviewTextState.Visible ? r.Comment : null, r.SubmittedAt)).ToList());
    }
}

// ---------- Moderação (Backoffice) ----------

public sealed record ListModerationReviewsQuery : IQuery<IReadOnlyList<ModerationReviewDto>>;

internal sealed class ListModerationReviewsHandler(IReviewsStore store)
    : IQueryHandler<ListModerationReviewsQuery, IReadOnlyList<ModerationReviewDto>>
{
    public async Task<Result<IReadOnlyList<ModerationReviewDto>>> Handle(ListModerationReviewsQuery request, CancellationToken cancellationToken) =>
        (await store.ListPendingModerationAsync(100, cancellationToken)).Select(ReviewMap.Moderation).ToList();
}

public sealed record ModerateReviewCommand(Guid ReviewId, bool Approve, string? Reason) : ICommand<ModerationReviewDto>;

internal sealed class ModerateReviewHandler(IReviewsStore store, ISellerContextSetter scope, IAuditTrail audit)
    : ICommandHandler<ModerateReviewCommand, ModerationReviewDto>
{
    public async Task<Result<ModerationReviewDto>> Handle(ModerateReviewCommand request, CancellationToken cancellationToken)
    {
        var review = await store.GetOfAnyAsync(request.ReviewId, cancellationToken);
        if (review is null)
        {
            return ReviewErrors.NotFound;
        }

        scope.SetSeller(review.SellerId);
        if (request.Approve)
        {
            review.ApproveText();
            audit.Record(new AuditChange(review.SellerId, "review", review.Id, "review.approved"));
        }
        else
        {
            review.RemoveText(request.Reason);
            audit.Record(new AuditChange(review.SellerId, "review", review.Id, "review.removed", After: new Dictionary<string, string?> { ["reason"] = review.ModerationReason }));
        }

        await store.SaveChangesAsync(cancellationToken);
        return ReviewMap.Moderation(review);
    }
}

// ---------- Eventos ----------

internal sealed class RecalculateStoreRatingHandler(StoreRatingUpdater updater)
    : IIntegrationEventHandler<ReviewSubmittedIntegrationEvent>
{
    public async Task Handle(ReviewSubmittedIntegrationEvent e, CancellationToken cancellationToken)
    {
        if (e.Target == ReviewTargets.Store)
        {
            await updater.RecalculateAsync(e.StoreId, cancellationToken);
        }
    }
}

/// <summary>LGPD (SPEC-REV-001 §6.7): exclusão de conta anonimiza o autor e mantém a nota.</summary>
internal sealed class AnonymizeAuthorOnAccountDeletedHandler(IReviewsStore store, ISellerContextSetter scope)
    : IIntegrationEventHandler<AccountDeletedIntegrationEvent>
{
    public async Task Handle(AccountDeletedIntegrationEvent e, CancellationToken cancellationToken)
    {
        var reviews = await store.ListByAuthorAsync(e.AccountId, cancellationToken);
        foreach (var group in reviews.GroupBy(r => r.SellerId))
        {
            scope.SetSeller(group.Key);
            foreach (var review in group)
            {
                review.AnonymizeAuthor();
            }

            await store.SaveChangesAsync(cancellationToken);
        }
    }
}
