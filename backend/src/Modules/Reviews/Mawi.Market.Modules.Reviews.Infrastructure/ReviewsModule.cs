using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Mawi.Market.Application;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Infrastructure;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Reviews.Application;
using Mawi.Market.Modules.Reviews.Contracts;
using Mawi.Market.Modules.Reviews.Domain;
using Mawi.Market.Web;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Modules;
using Mawi.Market.Web.Sellers;

namespace Mawi.Market.Modules.Reviews.Infrastructure;

/// <summary>Avaliações de loja e entregador após pedido entregue (SPEC-REV-001).</summary>
public sealed class ReviewsModule : IModule, IModuleMigrator
{
    public string Code => ReviewsModuleInfo.Code;

    public bool IsCore => true;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<ReviewsDbContext>(
            ReviewsModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);
        services.AddScoped<IReviewsStore, ReviewsStore>();
        services.AddScoped<IReviewsSearchSource, ReviewsSearchSource>();
        services.AddScoped<StoreRatingUpdater>();
        services.AddHandlersFromAssembly(typeof(IReviewsStore).Assembly);
        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<ReviewsDbContext>>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        var me = api.MapGroup("/me/orders").WithTags("Reviews").RequireAuthorization();

        me.MapPut("/{id:guid}/reviews/{target}", async (Guid id, string target, SubmitReviewBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new SubmitReviewCommand(id, target, body.Rating, body.Tags, body.Comment), ct)).ToHttp())
            .Produces<ReviewDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("SubmitOrderReview");

        me.MapGet("/{id:guid}/reviews", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListMyOrderReviewsQuery(id), ct)).ToHttp())
            .Produces<IReadOnlyList<ReviewDto>>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("ListMyOrderReviews");

        api.MapGet("/public/sellers/{slug}/reviews", async (string slug, int? page, int? pageSize, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListPublicStoreReviewsQuery(slug, page ?? 1, pageSize ?? 20), ct)).ToHttp())
            .WithTags("Public")
            .AllowAnonymous()
            .RequireRateLimiting(WebComposition.PublicRateLimit)
            .CacheOutput(PublicCache.Short)
            .Produces<PublicStoreReviewsDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("ListPublicStoreReviews");

        var seller = api.MapGroup("/seller/reviews").WithTags("SellerReviews").RequireSeller();

        seller.MapGet("/", async (string? target, int? page, int? pageSize, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListSellerReviewsQuery(target, page ?? 1, pageSize ?? 20), ct)).ToHttp())
            .Produces<SellerReviewsPageDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("ListSellerReviews");

        seller.MapPost("/{id:guid}/answer", async (Guid id, AnswerReviewBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new AnswerReviewCommand(id, body.Text), ct)).ToHttp())
            .Produces<SellerReviewDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("AnswerReview");

        api.MapGet("/courier/reviews", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListCourierMyReviewsQuery(), ct)).ToHttp())
            .WithTags("Courier")
            .RequireSeller()
            .Produces<CourierMyReviewsDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("ListCourierMyReviews");

        var admin = api.MapGroup("/admin/reviews").WithTags("Backoffice").RequirePermission(ReviewsPermissions.Moderate);

        admin.MapGet("/moderation", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListModerationReviewsQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<ModerationReviewDto>>()
            .WithName("ListReviewsModeration");

        admin.MapPost("/{id:guid}/approve", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ModerateReviewCommand(id, Approve: true, Reason: null), ct)).ToHttp())
            .Produces<ModerationReviewDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("ApproveReview");

        admin.MapPost("/{id:guid}/remove", async (Guid id, ModerateReviewBody? body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ModerateReviewCommand(id, Approve: false, Reason: body?.Reason), ct)).ToHttp())
            .Produces<ModerationReviewDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("RemoveReviewText");
    }

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<ReviewsDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}

public sealed record SubmitReviewBody(int Rating, IReadOnlyList<string>? Tags, string? Comment);

public sealed record AnswerReviewBody(string Text);

public sealed record ModerateReviewBody(string? Reason);

/// <summary>Schema "reviews" (SPEC-REV-001 §6.4).</summary>
public sealed class ReviewsDbContext(DbContextOptions<ReviewsDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services)
{
    public override string Schema => ReviewsModuleInfo.Schema;

    public DbSet<Review> Reviews => Set<Review>();

    public DbSet<StoreRating> StoreRatings => Set<StoreRating>();
}

internal sealed class ReviewConfiguration : IEntityTypeConfiguration<Review>
{
    public void Configure(EntityTypeBuilder<Review> builder)
    {
        builder.ToTable("reviews");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.AuthorFirstName).HasMaxLength(60);
        builder.Property(x => x.Target).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Tags).HasJsonConversion();
        builder.Property(x => x.Comment).HasMaxLength(500);
        builder.Property(x => x.TextState).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.ModerationReason).HasMaxLength(200);
        builder.Property(x => x.AnswerText).HasMaxLength(500);
        builder.HasIndex(x => new { x.OrderId, x.Target }).IsUnique();
        builder.HasIndex(x => new { x.SellerId, x.SubmittedAt });
        builder.HasIndex(x => x.TextState);
    }
}

internal sealed class StoreRatingConfiguration : IEntityTypeConfiguration<StoreRating>
{
    public void Configure(EntityTypeBuilder<StoreRating> builder)
    {
        builder.ToTable("store_ratings");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Average).HasPrecision(3, 1);
        builder.Property(x => x.WeightedSum).HasPrecision(12, 2);
        builder.HasIndex(x => x.SellerId).IsUnique();
    }
}

internal sealed class ReviewsStore(ReviewsDbContext db) : IReviewsStore
{
    public Task<Review?> FindByOrderAndTargetAsync(Guid orderId, ReviewTarget target, CancellationToken cancellationToken) =>
        db.Reviews.IgnoreQueryFilters().SingleOrDefaultAsync(r => r.OrderId == orderId && r.Target == target, cancellationToken);

    public async Task<IReadOnlyList<Review>> ListByOrderForCustomerAsync(Guid orderId, Guid customerId, CancellationToken cancellationToken) =>
        await db.Reviews.IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.OrderId == orderId && r.AuthorAccountId == customerId)
            .OrderBy(r => r.Target)
            .ToListAsync(cancellationToken);

    public Task<Review?> GetOfAnyAsync(Guid id, CancellationToken cancellationToken) =>
        db.Reviews.IgnoreQueryFilters().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);

    public Task<Review?> GetSellerReviewAsync(Guid id, CancellationToken cancellationToken) =>
        db.Reviews.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);

    public async Task<IReadOnlyList<RatingSample>> ListStoreSamplesSinceAsync(Guid sellerId, DateTimeOffset since, CancellationToken cancellationToken) =>
        await db.Reviews.IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.SellerId == sellerId && r.Target == ReviewTarget.Store && r.SubmittedAt >= since)
            .Select(r => new RatingSample(r.Rating, r.SubmittedAt))
            .ToListAsync(cancellationToken);

    public Task<StoreRating?> GetStoreRatingAsync(Guid sellerId, CancellationToken cancellationToken) =>
        db.StoreRatings.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(s => s.SellerId == sellerId, cancellationToken);

    public async Task<(IReadOnlyList<Review> Items, int Total)> ListPublicStoreReviewsAsync(Guid sellerId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.Reviews.IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.SellerId == sellerId && r.Target == ReviewTarget.Store)
            .OrderByDescending(r => r.SubmittedAt);
        var total = await query.CountAsync(cancellationToken);
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<(IReadOnlyList<Review> Items, int Total)> ListSellerReviewsAsync(ReviewTarget? target, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.Reviews.AsNoTracking();
        if (target is { } t)
        {
            query = query.Where(r => r.Target == t);
        }

        query = query.OrderByDescending(r => r.SubmittedAt);
        var total = await query.CountAsync(cancellationToken);
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<IReadOnlyList<Review>> ListSellerCourierReviewsAsync(CancellationToken cancellationToken) =>
        await db.Reviews.AsNoTracking()
            .Where(r => r.Target == ReviewTarget.Courier)
            .OrderByDescending(r => r.SubmittedAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Review>> ListCourierOwnReviewsAsync(Guid sellerId, Guid courierAccountId, CancellationToken cancellationToken) =>
        await db.Reviews.IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.SellerId == sellerId && r.Target == ReviewTarget.Courier && r.TargetId == courierAccountId)
            .OrderByDescending(r => r.SubmittedAt)
            .Take(100)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Review>> ListPendingModerationAsync(int take, CancellationToken cancellationToken) =>
        await db.Reviews.IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.TextState == ReviewTextState.InModeration)
            .OrderBy(r => r.SubmittedAt)
            .Take(take)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Review>> ListByAuthorAsync(Guid accountId, CancellationToken cancellationToken) =>
        await db.Reviews.IgnoreQueryFilters()
            .Where(r => r.AuthorAccountId == accountId)
            .ToListAsync(cancellationToken);

    public void Add(Review review) => db.Reviews.Add(review);

    public Task UpsertStoreRatingAsync(StoreRating rating, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO reviews.store_ratings
                (id, seller_id, average, review_count, weighted_sum, weight_total, recalculated_at, created_at, updated_at)
            VALUES
                ({rating.Id}, {rating.SellerId}, {rating.Average}, {rating.ReviewCount}, {rating.WeightedSum}, {rating.WeightTotal}, {rating.RecalculatedAt}, {rating.RecalculatedAt}, {rating.RecalculatedAt})
            ON CONFLICT (seller_id) DO UPDATE SET
                average = EXCLUDED.average,
                review_count = EXCLUDED.review_count,
                weighted_sum = EXCLUDED.weighted_sum,
                weight_total = EXCLUDED.weight_total,
                recalculated_at = EXCLUDED.recalculated_at,
                updated_at = EXCLUDED.updated_at
            """,
            cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

internal sealed class ReviewsDbContextDesignFactory : IDesignTimeDbContextFactory<ReviewsDbContext>
{
    public ReviewsDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection().AddMarketInfrastructure().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<ReviewsDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", ReviewsModuleInfo.Schema).UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new ReviewsDbContext(options, services);
    }
}
