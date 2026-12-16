using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Ads.Contracts;
using Mawi.Market.Modules.Ads.Domain;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Chat.Contracts;
using Mawi.Market.Modules.Listings.Contracts;
using Mawi.Market.Modules.Trust.Contracts;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace Mawi.Market.Modules.Ads.Application;

public sealed class AdsOptions
{
    public const string Section = "Ads";

    public long BumpPriceCents { get; set; } = 990;
    public int BumpRenewValidityDays { get; set; } = 60;

    public long CategoryHighlightPriceCents { get; set; } = 2_990;
    public int CategoryHighlightDays { get; set; } = 7;

    public long HomeShowcasePriceCents { get; set; } = 4_990;
    public int HomeShowcaseDays { get; set; } = 3;

    public long ProMonthlyPriceCents { get; set; } = 9_990;
    public int ProMonthlyDays { get; set; } = 30;
    public int ProMaxPerCategory { get; set; } = 50;
    public int ProMaxTotal { get; set; } = 200;

    public (long PriceCents, int DurationDays)? ResolvePackage(string code) => code.Trim().ToLowerInvariant() switch
    {
        AdPackageCodes.Bump => (BumpPriceCents, 0),
        AdPackageCodes.CategoryHighlight => (CategoryHighlightPriceCents, CategoryHighlightDays),
        AdPackageCodes.HomeShowcase => (HomeShowcasePriceCents, HomeShowcaseDays),
        AdPackageCodes.ProMonthly => (ProMonthlyPriceCents, ProMonthlyDays),
        _ => null,
    };
}

public interface IAdsStore
{
    Task<AdOrder?> GetOrderAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<AdOrder>> ListOrdersByAccountAsync(Guid accountId, CancellationToken cancellationToken);

    Task<IReadOnlyList<AdOrder>> ListActiveOrdersForListingAsync(Guid listingId, DateTimeOffset now, CancellationToken cancellationToken);

    Task<IReadOnlyList<AdOrder>> ListActiveOrdersForListingsAsync(IReadOnlyCollection<Guid> listingIds, DateTimeOffset now, CancellationToken cancellationToken);

    Task<IReadOnlyList<AdOrder>> ListActiveHomeShowcaseOrdersAsync(DateTimeOffset now, CancellationToken cancellationToken);

    Task<ProfessionalSubscription?> GetSubscriptionByAccountAsync(Guid accountId, CancellationToken cancellationToken);

    Task<ListingMetric?> GetMetricAsync(Guid listingId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ListingMetric>> ListMetricsByOwnerAsync(Guid ownerAccountId, CancellationToken cancellationToken);

    void AddOrder(AdOrder order);

    void AddSubscription(ProfessionalSubscription subscription);

    void AddMetric(ListingMetric metric);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

// ---------- DTOs ----------

public sealed record AdPlanDto(
    string Code,
    long PriceCents,
    int DurationDays,
    bool RequiresListing,
    int? MaxPerCategory,
    int? MaxTotal);

public sealed record AdOrderDto(
    Guid Id,
    Guid? ListingId,
    string PackageCode,
    long PriceCents,
    int DurationDays,
    string Status,
    string PaymentRef,
    string PixCode,
    DateTimeOffset? StartsAt,
    DateTimeOffset? EndsAt,
    string? CancelledReason,
    DateTimeOffset? RefundedAt,
    DateTimeOffset CreatedAt);

public sealed record ProSubscriptionDto(
    bool IsActive,
    int MaxPerCategory,
    int MaxTotal,
    DateTimeOffset? StartsAt,
    DateTimeOffset? EndsAt);

public sealed record ListingMetricDto(
    Guid ListingId,
    int ViewsCount,
    int LeadsCount,
    DateTimeOffset UpdatedAt);

public sealed record AdStatsDto(
    int TotalViews,
    int TotalLeads,
    IReadOnlyList<ListingMetricDto> Listings);

public sealed record ShowcaseListingDto(
    Guid ListingId,
    string Slug,
    string Title,
    long? PriceCents,
    string Condition,
    string City,
    string State,
    string District,
    string? CoverThumbUrl,
    DateTimeOffset HighlightEndsAt);

internal static class AdsMap
{
    public static string StatusName(AdOrderStatus status) => status switch
    {
        AdOrderStatus.PendingPayment => "pending_payment",
        AdOrderStatus.Active => "active",
        AdOrderStatus.Expired => "expired",
        AdOrderStatus.CancelledByModeration => "cancelled_by_moderation",
        AdOrderStatus.RefundedSystemError => "refunded_system_error",
        _ => "pending_payment",
    };

    public static AdOrderDto Order(AdOrder o) => new(
        o.Id,
        o.ListingId,
        o.PackageCode,
        o.PriceCents,
        o.DurationDays,
        StatusName(o.Status),
        o.PaymentRef,
        o.PixCode,
        o.StartsAt,
        o.EndsAt,
        o.CancelledReason,
        o.RefundedAt,
        o.CreatedAt);
}

// ---------- Consultas públicas ----------

public sealed record ListAdPlansQuery : IQuery<IReadOnlyList<AdPlanDto>>;

internal sealed class ListAdPlansHandler(AdsOptions options) : IQueryHandler<ListAdPlansQuery, IReadOnlyList<AdPlanDto>>
{
    public Task<Result<IReadOnlyList<AdPlanDto>>> Handle(ListAdPlansQuery request, CancellationToken cancellationToken)
    {
        IReadOnlyList<AdPlanDto> plans =
        [
            new(AdPackageCodes.Bump, options.BumpPriceCents, 0, true, null, null),
            new(AdPackageCodes.CategoryHighlight, options.CategoryHighlightPriceCents, options.CategoryHighlightDays, true, null, null),
            new(AdPackageCodes.HomeShowcase, options.HomeShowcasePriceCents, options.HomeShowcaseDays, true, null, null),
            new(AdPackageCodes.ProMonthly, options.ProMonthlyPriceCents, options.ProMonthlyDays, false, options.ProMaxPerCategory, options.ProMaxTotal),
        ];
        return Task.FromResult(Result.Success(plans));
    }
}

public sealed record ListHomeShowcaseQuery(string? City, int Limit = 12) : IQuery<IReadOnlyList<ShowcaseListingDto>>;

internal sealed class ListHomeShowcaseHandler(
    IAdsStore store,
    IListingsSearchSource listings,
    IClock clock) : IQueryHandler<ListHomeShowcaseQuery, IReadOnlyList<ShowcaseListingDto>>
{
    public async Task<Result<IReadOnlyList<ShowcaseListingDto>>> Handle(ListHomeShowcaseQuery request, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var active = await store.ListActiveHomeShowcaseOrdersAsync(now, cancellationToken);
        if (active.Count == 0)
        {
            return Array.Empty<ShowcaseListingDto>();
        }

        var endsByListing = active
            .Where(o => o.ListingId.HasValue && o.EndsAt.HasValue)
            .GroupBy(o => o.ListingId!.Value)
            .ToDictionary(g => g.Key, g => g.Max(x => x.EndsAt!.Value));

        var published = await listings.ListPublishedListingsAsync(cancellationToken);
        var cityFilter = string.IsNullOrWhiteSpace(request.City) ? null : request.City.Trim();
        var limit = Math.Clamp(request.Limit <= 0 ? 12 : request.Limit, 1, 30);

        var items = published
            .Where(l => endsByListing.ContainsKey(l.ListingId))
            .Where(l => cityFilter is null || string.Equals(l.City, cityFilter, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(l => endsByListing[l.ListingId])
            .Take(limit)
            .Select(l => new ShowcaseListingDto(
                l.ListingId,
                l.Slug,
                l.Title,
                l.PriceCents,
                l.Condition,
                l.City,
                l.State,
                l.District,
                l.CoverThumbUrl,
                endsByListing[l.ListingId]))
            .ToList();

        return items;
    }
}

public sealed record RecordListingViewCommand(Guid ListingId) : ICommand;

internal sealed class RecordListingViewHandler(
    IAdsStore store,
    IListingModerationCallback listings,
    IClock clock) : ICommandHandler<RecordListingViewCommand>
{
    public async Task<Result> Handle(RecordListingViewCommand request, CancellationToken cancellationToken)
    {
        var snapshot = await listings.GetListingAsync(request.ListingId, cancellationToken);
        if (snapshot is null || !string.Equals(snapshot.Status, "published", StringComparison.OrdinalIgnoreCase))
        {
            return Result.Success();
        }

        var now = clock.UtcNow;
        var metric = await store.GetMetricAsync(request.ListingId, cancellationToken);
        if (metric is null)
        {
            metric = ListingMetric.Create(request.ListingId, snapshot.OwnerAccountId, now);
            store.AddMetric(metric);
        }

        metric.IncrementViews(now);
        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

// ---------- Comandos e consultas do anunciante (/api/v1/me/ads) ----------

public sealed record CreateAdOrderCommand(string PackageCode, Guid? ListingId) : ICommand<AdOrderDto>;

internal sealed class CreateAdOrderHandler(
    IAdsStore store,
    IListingModerationCallback listings,
    AdsOptions options,
    ICurrentUser user,
    IClock clock) : ICommandHandler<CreateAdOrderCommand, AdOrderDto>
{
    public async Task<Result<AdOrderDto>> Handle(CreateAdOrderCommand request, CancellationToken cancellationToken)
    {
        var code = request.PackageCode?.Trim().ToLowerInvariant() ?? string.Empty;
        var pkg = options.ResolvePackage(code);
        if (pkg is null)
        {
            return AdsErrors.InvalidPackage;
        }

        var accountId = user.UserId!.Value;
        if (AdPackageCodes.RequiresListing(code))
        {
            if (!request.ListingId.HasValue)
            {
                return AdsErrors.ListingRequired;
            }

            var listing = await listings.GetListingAsync(request.ListingId.Value, cancellationToken);
            if (listing is null || listing.OwnerAccountId != accountId)
            {
                return AdsErrors.ListingNotFound;
            }

            var eligible = code == AdPackageCodes.Bump
                ? listing.Status is "published" or "expired"
                : listing.Status == "published";
            if (!eligible)
            {
                return AdsErrors.ListingNotEligible;
            }
        }

        var created = AdOrder.Create(accountId, request.ListingId, code, pkg.Value.PriceCents, pkg.Value.DurationDays, clock.UtcNow);
        if (created.IsFailure)
        {
            return created.Error;
        }

        store.AddOrder(created.Value);
        await store.SaveChangesAsync(cancellationToken);
        return AdsMap.Order(created.Value);
    }
}

public sealed record ConfirmSimulatedAdPaymentCommand(Guid OrderId) : ICommand<AdOrderDto>;

internal sealed class ConfirmSimulatedAdPaymentHandler(
    IAdsStore store,
    IListingModerationCallback listings,
    AdsOptions options,
    ICurrentUser user,
    IAuditTrail audit,
    IClock clock) : ICommandHandler<ConfirmSimulatedAdPaymentCommand, AdOrderDto>
{
    public async Task<Result<AdOrderDto>> Handle(ConfirmSimulatedAdPaymentCommand request, CancellationToken cancellationToken)
    {
        var accountId = user.UserId!.Value;
        var order = await store.GetOrderAsync(request.OrderId, cancellationToken);
        if (order is null || order.AccountId != accountId)
        {
            return AdsErrors.OrderNotFound;
        }

        var now = clock.UtcNow;
        var activated = order.Activate(now);
        if (activated.IsFailure)
        {
            return activated.Error;
        }

        if (order.PackageCode == AdPackageCodes.ProMonthly)
        {
            var sub = await store.GetSubscriptionByAccountAsync(accountId, cancellationToken);
            if (sub is null)
            {
                sub = ProfessionalSubscription.Create(accountId, order.Id, order.DurationDays, options.ProMaxPerCategory, options.ProMaxTotal, now);
                store.AddSubscription(sub);
            }
            else
            {
                sub.Extend(order.Id, order.DurationDays, options.ProMaxPerCategory, options.ProMaxTotal, now);
            }
        }

        audit.Record(new AuditChange(
            null,
            "ad_order",
            order.Id,
            "ads.order_activated",
            After: new Dictionary<string, string?>
            {
                ["packageCode"] = order.PackageCode,
                ["listingId"] = order.ListingId?.ToString(),
                ["priceCents"] = order.PriceCents.ToString(),
            }));

        await store.SaveChangesAsync(cancellationToken);

        // Aplica efeito imediato no anúncio e notifica Search via Outbox de listings
        if (order.ListingId is { } listingId)
        {
            if (order.PackageCode == AdPackageCodes.Bump)
            {
                await listings.ApplyBumpAsync(listingId, accountId, options.BumpRenewValidityDays, cancellationToken);
            }
            else
            {
                await listings.NotifyBoostChangedAsync(listingId, cancellationToken);
            }
        }

        return AdsMap.Order(order);
    }
}

public sealed record ListMyAdOrdersQuery : IQuery<IReadOnlyList<AdOrderDto>>;

internal sealed class ListMyAdOrdersHandler(IAdsStore store, ICurrentUser user)
    : IQueryHandler<ListMyAdOrdersQuery, IReadOnlyList<AdOrderDto>>
{
    public async Task<Result<IReadOnlyList<AdOrderDto>>> Handle(ListMyAdOrdersQuery request, CancellationToken cancellationToken)
    {
        var orders = await store.ListOrdersByAccountAsync(user.UserId!.Value, cancellationToken);
        return orders.Select(AdsMap.Order).ToList();
    }
}

public sealed record GetMyProSubscriptionQuery : IQuery<ProSubscriptionDto>;

internal sealed class GetMyProSubscriptionHandler(IAdsStore store, ICurrentUser user, IClock clock)
    : IQueryHandler<GetMyProSubscriptionQuery, ProSubscriptionDto>
{
    public async Task<Result<ProSubscriptionDto>> Handle(GetMyProSubscriptionQuery request, CancellationToken cancellationToken)
    {
        var sub = await store.GetSubscriptionByAccountAsync(user.UserId!.Value, cancellationToken);
        var now = clock.UtcNow;
        if (sub is null || !sub.IsActiveAt(now))
        {
            return new ProSubscriptionDto(false, 0, 0, sub?.StartsAt, sub?.EndsAt);
        }

        return new ProSubscriptionDto(true, sub.MaxPerCategory, sub.MaxTotal, sub.StartsAt, sub.EndsAt);
    }
}

public sealed record GetMyAdStatsQuery : IQuery<AdStatsDto>;

internal sealed class GetMyAdStatsHandler(IAdsStore store, ICurrentUser user, IClock clock)
    : IQueryHandler<GetMyAdStatsQuery, AdStatsDto>
{
    public async Task<Result<AdStatsDto>> Handle(GetMyAdStatsQuery request, CancellationToken cancellationToken)
    {
        var accountId = user.UserId!.Value;
        var sub = await store.GetSubscriptionByAccountAsync(accountId, cancellationToken);
        if (sub is null || !sub.IsActiveAt(clock.UtcNow))
        {
            return AdsErrors.ProRequired;
        }

        var metrics = await store.ListMetricsByOwnerAsync(accountId, cancellationToken);
        var items = metrics.Select(m => new ListingMetricDto(m.ListingId, m.ViewsCount, m.LeadsCount, m.UpdatedAt)).ToList();
        return new AdStatsDto(items.Sum(i => i.ViewsCount), items.Sum(i => i.LeadsCount), items);
    }
}

// ---------- Backoffice: estorno por erro do sistema (RN-CLS-13) ----------

public sealed record RefundAdOrderSystemErrorCommand(Guid OrderId, string Reason) : ICommand<AdOrderDto>;

internal sealed class RefundAdOrderSystemErrorHandler(
    IAdsStore store,
    IListingModerationCallback listings,
    ICurrentUser user,
    IAuditTrail audit,
    IClock clock) : ICommandHandler<RefundAdOrderSystemErrorCommand, AdOrderDto>
{
    public async Task<Result<AdOrderDto>> Handle(RefundAdOrderSystemErrorCommand request, CancellationToken cancellationToken)
    {
        if (!user.HasPermission(AdsPermissions.Manage))
        {
            return Error.Forbidden("ads.forbidden", "Sua conta não tem permissão para estornar pedidos de destaque.");
        }

        var order = await store.GetOrderAsync(request.OrderId, cancellationToken);
        if (order is null)
        {
            return AdsErrors.OrderNotFound;
        }

        var now = clock.UtcNow;
        var res = order.RefundSystemError(request.Reason, now);
        if (res.IsFailure)
        {
            return res.Error;
        }

        audit.Record(new AuditChange(
            null,
            "ad_order",
            order.Id,
            "ads.refund_system_error",
            After: new Dictionary<string, string?>
            {
                ["reason"] = order.CancelledReason,
                ["priceCents"] = order.PriceCents.ToString(),
            }));

        await store.SaveChangesAsync(cancellationToken);

        if (order.ListingId is { } listingId)
        {
            await listings.NotifyBoostChangedAsync(listingId, cancellationToken);
        }

        return AdsMap.Order(order);
    }
}

// ---------- Eventos de integração (RN-CLS-13 e contagem de leads R7) ----------

internal sealed class AdsEventHandlers(
    IAdsStore store,
    IAuditTrail audit,
    IClock clock,
    ILogger<AdsEventHandlers> logger)
    : IIntegrationEventHandler<ListingModerationDecidedIntegrationEvent>,
      IIntegrationEventHandler<ChatConversationOpenedIntegrationEvent>
{
    public async Task Handle(ListingModerationDecidedIntegrationEvent e, CancellationToken cancellationToken)
    {
        if (e.Action is not ("reject" or "remove" or "ban_owner"))
        {
            return;
        }

        var now = clock.UtcNow;
        var active = await store.ListActiveOrdersForListingAsync(e.ListingId, now, cancellationToken);
        if (active.Count == 0)
        {
            return;
        }

        foreach (var order in active)
        {
            if (order.CancelByModeration(e.Reason, now).IsSuccess)
            {
                audit.Record(new AuditChange(
                    null,
                    "ad_order",
                    order.Id,
                    "ads.cancelled_by_moderation_no_refund",
                    After: new Dictionary<string, string?>
                    {
                        ["listingId"] = e.ListingId.ToString(),
                        ["moderationAction"] = e.Action,
                        ["reason"] = e.Reason,
                    }));
            }
        }

        await store.SaveChangesAsync(cancellationToken);
        logger.LogInformation("RN-CLS-13: {Count} destaque(s) do anúncio {ListingId} cancelado(s) sem reembolso por moderação ({Action})", active.Count, e.ListingId, e.Action);
    }

    public async Task Handle(ChatConversationOpenedIntegrationEvent e, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var metric = await store.GetMetricAsync(e.ListingId, cancellationToken);
        if (metric is null)
        {
            metric = ListingMetric.Create(e.ListingId, e.SellerAccountId, now);
            store.AddMetric(metric);
        }

        metric.IncrementLeads(now);
        await store.SaveChangesAsync(cancellationToken);
    }
}
