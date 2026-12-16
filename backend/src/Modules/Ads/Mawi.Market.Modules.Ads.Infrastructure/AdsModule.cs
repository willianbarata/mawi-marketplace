using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Mawi.Market.Application;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Ads.Application;
using Mawi.Market.Modules.Ads.Contracts;
using Mawi.Market.Modules.Ads.Domain;
using Mawi.Market.Modules.Ads.Infrastructure.Persistence;
using Mawi.Market.Modules.Listings.Contracts;
using Mawi.Market.SharedKernel.Time;
using Mawi.Market.Web;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Modules;

namespace Mawi.Market.Modules.Ads.Infrastructure;

/// <summary>Módulo ads: destaques do Desapega (R6) e Plano Profissional (R7) — SPEC-ADS-001.</summary>
public sealed class AdsModule : IModule, IModuleMigrator
{
    public string Code => AdsModuleInfo.Code;

    public bool IsCore => false;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<AdsDbContext>(
            AdsModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);

        var options = configuration.GetSection(AdsOptions.Section).Get<AdsOptions>() ?? new AdsOptions();
        services.AddSingleton(options);
        services.AddScoped<IAdsStore, AdsStore>();
        // Substitui as portas padrão registradas por ListingsModule (SPEC-ADS-001 §6).
        services.AddScoped<IListingBoostDirectory, AdsBoostDirectory>();
        services.AddScoped<IProfessionalPlanDirectory, AdsProfessionalPlanDirectory>();
        services.AddHandlersFromAssembly(typeof(IAdsStore).Assembly);

        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<AdsDbContext>>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        var pub = api.MapGroup("/public/ads").WithTags("PublicAds").AllowAnonymous().RequireRateLimiting(WebComposition.PublicRateLimit);

        pub.MapGet("/plans", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListAdPlansQuery(), ct)).ToHttp())
            .CacheOutput(PublicCache.Short)
            .Produces<IReadOnlyList<AdPlanDto>>()
            .WithName("ListAdPlans");

        pub.MapGet("/showcase", async (string? city, int? limit, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListHomeShowcaseQuery(city, limit ?? 12), ct)).ToHttp())
            .CacheOutput(PublicCache.Short)
            .Produces<IReadOnlyList<ShowcaseListingDto>>()
            .WithName("ListHomeShowcase");

        pub.MapPost("/listings/{listingId:guid}/view", async (Guid listingId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new RecordListingViewCommand(listingId), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("RecordListingView");

        var mine = api.MapGroup("/me/ads").WithTags("Ads").RequireAuthorization();

        mine.MapPost("/orders", async (CreateAdOrderBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new CreateAdOrderCommand(body.PackageCode, body.ListingId), ct)).ToCreated(o => $"/api/v1/me/ads/orders/{o.Id}"))
            .Produces<AdOrderDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("CreateAdOrder");

        mine.MapPost("/orders/{orderId:guid}/confirm-simulated", async (Guid orderId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ConfirmSimulatedAdPaymentCommand(orderId), ct)).ToHttp())
            .Produces<AdOrderDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("ConfirmSimulatedAdPayment");

        mine.MapGet("/orders", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListMyAdOrdersQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<AdOrderDto>>()
            .WithName("ListMyAdOrders");

        mine.MapGet("/subscription", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new GetMyProSubscriptionQuery(), ct)).ToHttp())
            .Produces<ProSubscriptionDto>()
            .WithName("GetMyProSubscription");

        mine.MapGet("/stats", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new GetMyAdStatsQuery(), ct)).ToHttp())
            .Produces<AdStatsDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("GetMyAdStats");

        var admin = api.MapGroup("/admin/ads").WithTags("BackofficeAds").RequirePermission(AdsPermissions.Manage);

        admin.MapPost("/orders/{orderId:guid}/refund-system-error", async (Guid orderId, AdRefundBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new RefundAdOrderSystemErrorCommand(orderId, body.Reason), ct)).ToHttp())
            .Produces<AdOrderDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("RefundAdOrderSystemError");
    }

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        await services.GetRequiredService<AdsDbContext>().Database.MigrateAsync(cancellationToken);
}

public sealed record CreateAdOrderBody(string PackageCode, Guid? ListingId);

public sealed record AdRefundBody(string Reason);

internal sealed class AdsStore(AdsDbContext db) : IAdsStore
{
    public Task<AdOrder?> GetOrderAsync(Guid id, CancellationToken cancellationToken) =>
        db.Orders.SingleOrDefaultAsync(o => o.Id == id, cancellationToken);

    public async Task<IReadOnlyList<AdOrder>> ListOrdersByAccountAsync(Guid accountId, CancellationToken cancellationToken) =>
        await db.Orders.AsNoTracking()
            .Where(o => o.AccountId == accountId)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AdOrder>> ListActiveOrdersForListingAsync(Guid listingId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.Orders
            .Where(o => o.ListingId == listingId && o.Status == AdOrderStatus.Active && (o.EndsAt == null || o.EndsAt > now))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AdOrder>> ListActiveOrdersForListingsAsync(IReadOnlyCollection<Guid> listingIds, DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.Orders.AsNoTracking()
            .Where(o => o.ListingId != null && listingIds.Contains(o.ListingId.Value) && o.Status == AdOrderStatus.Active && (o.EndsAt == null || o.EndsAt > now))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AdOrder>> ListActiveHomeShowcaseOrdersAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.Orders.AsNoTracking()
            .Where(o => o.PackageCode == AdPackageCodes.HomeShowcase && o.Status == AdOrderStatus.Active && o.EndsAt != null && o.EndsAt > now)
            .OrderByDescending(o => o.EndsAt)
            .ToListAsync(cancellationToken);

    public Task<ProfessionalSubscription?> GetSubscriptionByAccountAsync(Guid accountId, CancellationToken cancellationToken) =>
        db.Subscriptions.SingleOrDefaultAsync(s => s.AccountId == accountId, cancellationToken);

    public Task<ListingMetric?> GetMetricAsync(Guid listingId, CancellationToken cancellationToken) =>
        db.Metrics.SingleOrDefaultAsync(m => m.ListingId == listingId, cancellationToken);

    public async Task<IReadOnlyList<ListingMetric>> ListMetricsByOwnerAsync(Guid ownerAccountId, CancellationToken cancellationToken) =>
        await db.Metrics.AsNoTracking()
            .Where(m => m.OwnerAccountId == ownerAccountId)
            .OrderByDescending(m => m.LeadsCount)
            .ThenByDescending(m => m.ViewsCount)
            .ToListAsync(cancellationToken);

    public void AddOrder(AdOrder order) => db.Orders.Add(order);

    public void AddSubscription(ProfessionalSubscription subscription) => db.Subscriptions.Add(subscription);

    public void AddMetric(ListingMetric metric) => db.Metrics.Add(metric);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

internal sealed class AdsBoostDirectory(IAdsStore store, IClock clock) : IListingBoostDirectory
{
    public async Task<ListingBoostInfo?> GetActiveBoostAsync(Guid listingId, CancellationToken cancellationToken)
    {
        var map = await ListActiveBoostsAsync([listingId], cancellationToken);
        return map.GetValueOrDefault(listingId);
    }

    public async Task<IReadOnlyDictionary<Guid, ListingBoostInfo>> ListActiveBoostsAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken)
    {
        if (listingIds.Count == 0)
        {
            return new Dictionary<Guid, ListingBoostInfo>();
        }

        var now = clock.UtcNow;
        var active = await store.ListActiveOrdersForListingsAsync(listingIds, now, cancellationToken);
        var result = new Dictionary<Guid, ListingBoostInfo>();
        foreach (var group in active.Where(o => o.ListingId.HasValue).GroupBy(o => o.ListingId!.Value))
        {
            var maxRank = group.Max(o => AdPackageCodes.BoostRankFor(o.PackageCode));
            if (maxRank <= 0)
            {
                continue;
            }

            var isShowcase = group.Any(o => o.PackageCode == AdPackageCodes.HomeShowcase);
            var endsAt = group.Max(o => o.EndsAt);
            result[group.Key] = new ListingBoostInfo(maxRank, true, isShowcase, endsAt);
        }

        return result;
    }
}

internal sealed class AdsProfessionalPlanDirectory(IAdsStore store, IClock clock) : IProfessionalPlanDirectory
{
    public async Task<ProfessionalPlanLimits?> GetActivePlanAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var sub = await store.GetSubscriptionByAccountAsync(accountId, cancellationToken);
        var now = clock.UtcNow;
        if (sub is null || !sub.IsActiveAt(now))
        {
            return null;
        }

        return new ProfessionalPlanLimits(true, sub.MaxPerCategory, sub.MaxTotal, sub.EndsAt);
    }
}
