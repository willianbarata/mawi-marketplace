using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mawi.Market.Application;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Infrastructure;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Delivery.Application;
using Mawi.Market.Modules.Delivery.Contracts;
using Mawi.Market.Modules.Delivery.Domain;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Idempotency;
using Mawi.Market.Web.Modules;
using Mawi.Market.Web.Sellers;

namespace Mawi.Market.Modules.Delivery.Infrastructure;

/// <summary>Entrega pelo entregador da própria loja (SPEC-DLV-001).</summary>
public sealed class DeliveryModule : IModule, IModuleMigrator
{
    public string Code => DeliveryModuleInfo.Code;

    public bool IsCore => true;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<DeliveryDbContext>(
            DeliveryModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);
        var dispatchOptions = configuration.GetSection(DeliveryDispatchOptions.Section).Get<DeliveryDispatchOptions>() ?? new DeliveryDispatchOptions();
        services.AddSingleton(dispatchOptions);
        services.AddScoped<IDeliveryStore, DeliveryStore>();
        services.AddScoped<INetworkDispatchStore, NetworkDispatchStore>();
        services.AddScoped<DispatchEngine>();
        services.AddScoped<IDeliveryReviews, DeliveryReviews>();
        services.AddHandlersFromAssembly(typeof(IDeliveryStore).Assembly);
        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<DeliveryDbContext>>();
            services.AddSingleton<IHostedService, PositionRetentionJob>();
            services.AddSingleton<IHostedService, DispatchTimeoutJob>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        var seller = api.MapGroup("/seller").WithTags("StoreOrders").RequireSeller();

        seller.MapGet("/couriers", async (IDispatcher d, CancellationToken ct) => (await d.Send(new ListCouriersQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<CourierDto>>()
            .WithName("ListCouriers");

        seller.MapPost("/orders/{id:guid}/courier", async (Guid id, AssignBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new AssignCourierCommand(id, body.CourierAccountId), ct)).ToHttp())
            .WithIdempotency(required: false)
            .Produces<SellerDeliveryDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("AssignCourier");

        seller.MapGet("/orders/{id:guid}/delivery", async (Guid id, IDispatcher d, CancellationToken ct) => (await d.Send(new GetOrderDeliveryQuery(id), ct)).ToHttp())
            .Produces<SellerDeliveryDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetOrderDelivery");

        seller.MapGet("/orders/{id:guid}/delivery/proof", async (Guid id, IDispatcher d, IFileStorage files, HttpContext http, CancellationToken ct) =>
            {
                var key = await d.Send(new GetProofPhotoQuery(id), ct);
                return key.IsFailure ? ResultExtensions.Problem(key.Error) : await Files.ServeAsync(files, key.Value, ct, context: http);
            })
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetDeliveryProofPhoto");

        seller.MapPost("/orders/{id:guid}/dispatch-network", async (Guid id, RequestDispatchBody? body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new RequestNetworkDispatchCommand(id, body?.RequiresLargeVehicle ?? false), ct)).ToHttp())
            .WithIdempotency(required: false)
            .Produces<DispatchJobDto>()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .WithName("RequestNetworkDispatch");

        seller.MapGet("/orders/{id:guid}/dispatch", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new GetOrderDispatchStatusQuery(id), ct)).ToHttp())
            .Produces<DispatchJobDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetOrderDispatchStatus");

        seller.MapPost("/orders/{id:guid}/fallback-own-courier", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new FallbackToOwnCourierCommand(id), ct)).ToHttp())
            .Produces<DispatchJobDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("FallbackToOwnCourier");

        seller.MapPost("/orders/{id:guid}/cancel-no-courier", async (Guid id, CancelNoCourierBody? body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new CancelOrderNoCourierCommand(id, body?.Reason), ct)).ToHttp())
            .Produces<DispatchJobDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("CancelOrderNoCourier");

        api.MapGet("/public/delivery/dispatch-rules", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new GetDispatchRulesQuery(), ct)).ToHttp())
            .WithTags("PublicDelivery")
            .Produces<DispatchRulesDto>()
            .WithName("GetDispatchRules");

        var networkCourier = api.MapGroup("/courier/network").WithTags("NetworkCourier").RequireAuthorization();

        networkCourier.MapGet("/offers/current", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new GetCurrentNetworkOfferQuery(), ct)).ToHttp())
            .Produces<NetworkOfferDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetCurrentNetworkOffer");

        networkCourier.MapPost("/offers/{offerId:guid}/accept", async (Guid offerId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new AcceptNetworkOfferCommand(offerId), ct)).ToHttp())
            .WithIdempotency(required: false)
            .Produces<ActiveNetworkDeliveryDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("AcceptNetworkOffer");

        networkCourier.MapPost("/offers/{offerId:guid}/decline", async (Guid offerId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new DeclineNetworkOfferCommand(offerId), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("DeclineNetworkOffer");

        networkCourier.MapGet("/deliveries/active", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new GetActiveNetworkDeliveryQuery(), ct)).ToHttp())
            .Produces<ActiveNetworkDeliveryDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetActiveNetworkDelivery");

        networkCourier.MapGet("/deliveries/history", async (int? limit, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListNetworkDeliveryHistoryQuery(limit ?? 50), ct)).ToHttp())
            .Produces<IReadOnlyList<NetworkDeliveryHistoryItemDto>>()
            .WithName("ListNetworkDeliveryHistory");

        networkCourier.MapPost("/deliveries/{deliveryId:guid}/pickup", async (Guid deliveryId, NetworkPickupBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new PickupNetworkDeliveryCommand(deliveryId, body.PickupCode), ct)).ToHttp())
            .Produces<ActiveNetworkDeliveryDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("PickupNetworkDelivery");

        networkCourier.MapPost("/deliveries/{deliveryId:guid}/position", async (Guid deliveryId, NetworkPositionBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new TrackNetworkDeliveryPositionCommand(deliveryId, body.Latitude, body.Longitude), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("TrackNetworkDeliveryPosition");

        networkCourier.MapPost("/deliveries/{deliveryId:guid}/proof", async (Guid deliveryId, IFormFile file, IDispatcher d, CancellationToken ct) =>
            {
                var bytes = await Files.ReadAsync(file, FileKinds.MaxImageBytes, ct);
                return bytes.IsFailure ? ResultExtensions.Problem(bytes.Error) : (await d.Send(new UploadNetworkProofPhotoCommand(deliveryId, bytes.Value), ct)).ToHttp();
            })
            .DisableAntiforgery()
            .Accepts<IFormFile>("multipart/form-data")
            .Produces<ActiveNetworkDeliveryDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("UploadNetworkProofPhoto");

        networkCourier.MapPost("/deliveries/{deliveryId:guid}/complete", async (Guid deliveryId, NetworkCompleteBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new CompleteNetworkDeliveryCommand(deliveryId, body.Code), ct)).ToHttp())
            .Produces<ActiveNetworkDeliveryDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("CompleteNetworkDelivery");

        networkCourier.MapPost("/deliveries/{deliveryId:guid}/complete-with-support", async (Guid deliveryId, NetworkCompleteSupportBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new CompleteNetworkDeliveryWithSupportCommand(deliveryId, body.SupportNote), ct)).ToHttp())
            .Produces<ActiveNetworkDeliveryDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("CompleteNetworkDeliveryWithSupport");

        api.MapPost("/admin/delivery/process-dispatch-timeouts", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ProcessDispatchTimeoutsCommand(), ct)).ToHttp())
            .WithTags("BackofficeDelivery")
            .RequirePermission(DeliveryPermissions.Manage)
            .Produces<ProcessDispatchTimeoutsResultDto>()
            .WithName("ProcessDispatchTimeouts");

        var courier = api.MapGroup("/courier/deliveries").WithTags("Courier").RequireSeller();

        courier.MapGet("/", async (IDispatcher d, CancellationToken ct) => (await d.Send(new ListMyDeliveriesQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<CourierDeliveryDto>>()
            .WithName("ListMyDeliveries");

        MapAction(courier, "start", "StartDelivery", (id, _) => new CourierCommand(id, CourierAction.Start));
        MapAction(courier, "position", "SendCourierPosition", (id, b) => new CourierCommand(id, CourierAction.Position, Latitude: b?.Latitude, Longitude: b?.Longitude), idempotent: false);
        MapAction(courier, "confirm", "ConfirmDelivery", (id, b) => new CourierCommand(id, CourierAction.Confirm, Code: b?.Code, Justification: b?.Justification));
        courier.MapPost("/{id:guid}/proof", async (Guid id, IFormFile file, IDispatcher d, CancellationToken ct) =>
            {
                var bytes = await Files.ReadAsync(file, FileKinds.MaxImageBytes, ct);
                return bytes.IsFailure ? ResultExtensions.Problem(bytes.Error) : (await d.Send(new UploadProofPhotoCommand(id, bytes.Value), ct)).ToHttp();
            })
            .DisableAntiforgery()
            .Accepts<IFormFile>("multipart/form-data")
            .Produces<CourierDeliveryDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("UploadDeliveryProofPhoto");

        MapAction(courier, "cylinder", "ConfirmCylinder", (id, b) => new CourierCommand(id, CourierAction.Cylinder, Cylinder: b?.Cylinder));
        MapAction(courier, "age-check", "CheckCustomerDocument", (id, b) => new CourierCommand(id, CourierAction.AgeCheck, DocumentOk: b?.DocumentOk));

        api.MapGet("/me/orders/{id:guid}/tracking", async (Guid id, IDispatcher d, CancellationToken ct) => (await d.Send(new GetTrackingQuery(id), ct)).ToHttp())
            .WithTags("MyOrders")
            .RequireAuthorization()
            .Produces<TrackingDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetOrderTracking");
    }

    private static void MapAction(RouteGroupBuilder group, string path, string name, Func<Guid, CourierBody?, CourierCommand> command, bool idempotent = true)
    {
        var route = group.MapPost($"/{{id:guid}}/{path}", async (Guid id, CourierBody? body, IDispatcher d, CancellationToken ct) => (await d.Send(command(id, body), ct)).ToHttp())
            .Produces<CourierDeliveryDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName(name);
        if (idempotent)
        {
            route.WithIdempotency(required: false);
        }
    }

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<DeliveryDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}

public sealed record AssignBody(Guid CourierAccountId);

public sealed record RequestDispatchBody(bool RequiresLargeVehicle = false);

public sealed record CancelNoCourierBody(string? Reason = null);

public sealed record NetworkPickupBody(string PickupCode);

public sealed record NetworkPositionBody(double Latitude, double Longitude);

public sealed record NetworkCompleteBody(string Code);

public sealed record NetworkCompleteSupportBody(string SupportNote);

/// <summary>Corpo das ações do entregador (cada uma usa só os seus campos).</summary>
public sealed record CourierBody(double? Latitude, double? Longitude, string? Code, string? Justification, string? Cylinder, bool? DocumentOk);

/// <summary>Schema "delivery" (SPEC-DLV-001 §6.4 + SPEC-LOG-002).</summary>
public sealed class DeliveryDbContext(DbContextOptions<DeliveryDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services)
{
    public override string Schema => DeliveryModuleInfo.Schema;

    public DbSet<Domain.Delivery> Deliveries => Set<Domain.Delivery>();

    public DbSet<CourierPosition> Positions => Set<CourierPosition>();

    public DbSet<CityNetworkTariff> Tariffs => Set<CityNetworkTariff>();

    public DbSet<DispatchJob> DispatchJobs => Set<DispatchJob>();

    public DbSet<DispatchOffer> DispatchOffers => Set<DispatchOffer>();
}

internal sealed class DeliveryConfiguration : IEntityTypeConfiguration<Domain.Delivery>
{
    public void Configure(EntityTypeBuilder<Domain.Delivery> builder)
    {
        builder.ToTable("deliveries");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Mode).HasConversion<string>().HasMaxLength(20).HasDefaultValue(DeliveryMode.OwnStore);
        builder.Property(x => x.Cylinder).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Justification).HasMaxLength(300);
        builder.Property(x => x.ProofPhotoKey).HasMaxLength(200);
        builder.Property(x => x.PickupStoreName).HasMaxLength(160);
        builder.Property(x => x.PickupAddress).HasMaxLength(240);
        builder.Property(x => x.DestinationDistrict).HasMaxLength(120);
        builder.Property(x => x.DestinationCity).HasMaxLength(120);
        builder.Property(x => x.DestinationState).HasMaxLength(4);
        builder.Property(x => x.SupportContactNote).HasMaxLength(300);
        builder.Ignore(x => x.CodeLocked);
        builder.Ignore(x => x.MaxAttemptsForMode);
        builder.HasIndex(x => x.OrderId).IsUnique();
        builder.HasIndex(x => new { x.CourierAccountId, x.Status });
    }
}

internal sealed class CityNetworkTariffConfiguration : IEntityTypeConfiguration<CityNetworkTariff>
{
    public void Configure(EntityTypeBuilder<CityNetworkTariff> builder)
    {
        builder.ToTable("city_network_tariffs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.City).HasMaxLength(120).IsRequired();
        builder.Property(x => x.State).HasMaxLength(4).IsRequired();
        builder.HasIndex(x => new { x.City, x.State }).IsUnique();
    }
}

internal sealed class DispatchJobConfiguration : IEntityTypeConfiguration<DispatchJob>
{
    public void Configure(EntityTypeBuilder<DispatchJob> builder)
    {
        builder.ToTable("dispatch_jobs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.City).HasMaxLength(120).IsRequired();
        builder.Property(x => x.State).HasMaxLength(4).IsRequired();
        builder.Property(x => x.PickupStoreName).HasMaxLength(160).IsRequired();
        builder.Property(x => x.PickupAddress).HasMaxLength(240).IsRequired();
        builder.Property(x => x.DestinationDistrict).HasMaxLength(120).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.HasMany(x => x.Offers).WithOne().HasForeignKey(o => o.DispatchJobId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Offers).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(x => x.OrderId);
        builder.HasIndex(x => new { x.Status, x.TimeoutAt });
    }
}

internal sealed class DispatchOfferConfiguration : IEntityTypeConfiguration<DispatchOffer>
{
    public void Configure(EntityTypeBuilder<DispatchOffer> builder)
    {
        builder.ToTable("dispatch_offers");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.HasIndex(x => new { x.CourierAccountId, x.Status });
        builder.HasIndex(x => new { x.DispatchJobId, x.Status });
    }
}

internal sealed class CourierPositionConfiguration : IEntityTypeConfiguration<CourierPosition>
{
    public void Configure(EntityTypeBuilder<CourierPosition> builder)
    {
        builder.ToTable("courier_positions");
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.DeliveryId, x.At });
        builder.HasIndex(x => x.At);
    }
}

internal sealed class DeliveryStore(DeliveryDbContext db) : IDeliveryStore
{
    public Task<Domain.Delivery?> ForOrderOfAnyAsync(Guid orderId, CancellationToken cancellationToken) =>
        db.Deliveries.IgnoreQueryFilters().SingleOrDefaultAsync(d => d.OrderId == orderId, cancellationToken);

    public Task<Domain.Delivery?> GetOfAnyAsync(Guid deliveryId, CancellationToken cancellationToken) =>
        db.Deliveries.IgnoreQueryFilters().SingleOrDefaultAsync(d => d.Id == deliveryId, cancellationToken);

    public async Task<IReadOnlyList<Domain.Delivery>> ActiveForCourierAsync(Guid courierAccountId, CancellationToken cancellationToken) =>
        await db.Deliveries.IgnoreQueryFilters()
            .Where(d => d.CourierAccountId == courierAccountId && d.Status != DeliveryStatus.Delivered)
            .OrderBy(d => d.AssignedAt)
            .ToListAsync(cancellationToken);

    public Task<int> DeletePositionsBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        db.Positions.Where(p => p.At < cutoff).ExecuteDeleteAsync(cancellationToken);

    public void Add(Domain.Delivery delivery) => db.Deliveries.Add(delivery);

    public void Add(CourierPosition position) => db.Positions.Add(position);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

internal sealed class NetworkDispatchStore(DeliveryDbContext db) : INetworkDispatchStore
{
    public Task<CityNetworkTariff?> GetTariffAsync(string city, string state, CancellationToken cancellationToken) =>
        db.Tariffs.AsNoTracking().SingleOrDefaultAsync(t => t.City == city && t.State == state, cancellationToken);

    public Task<DispatchJob?> GetJobByOrderAsync(Guid orderId, CancellationToken cancellationToken) =>
        db.DispatchJobs.IgnoreQueryFilters()
            .Include(j => j.Offers)
            .OrderByDescending(j => j.CreatedAt)
            .FirstOrDefaultAsync(j => j.OrderId == orderId, cancellationToken);

    public Task<DispatchJob?> GetJobWithOffersAsync(Guid jobId, CancellationToken cancellationToken) =>
        db.DispatchJobs.IgnoreQueryFilters()
            .Include(j => j.Offers)
            .SingleOrDefaultAsync(j => j.Id == jobId, cancellationToken);

    public Task<DispatchOffer?> GetOfferWithJobAsync(Guid offerId, CancellationToken cancellationToken) =>
        db.DispatchOffers.SingleOrDefaultAsync(o => o.Id == offerId, cancellationToken);

    public Task<DispatchOffer?> GetCurrentPendingOfferForCourierAsync(Guid courierAccountId, CancellationToken cancellationToken) =>
        db.DispatchOffers
            .Where(o => o.CourierAccountId == courierAccountId && o.Status == DispatchOfferStatus.Pending)
            .OrderByDescending(o => o.OfferedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<DispatchJob>> ListSearchingJobsWithOffersAsync(CancellationToken cancellationToken) =>
        await db.DispatchJobs.IgnoreQueryFilters()
            .Include(j => j.Offers)
            .Where(j => j.Status == DispatchJobStatus.Searching)
            .OrderBy(j => j.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlySet<Guid>> GetBusyCourierAccountIdsAsync(IReadOnlyCollection<Guid> candidateAccountIds, CancellationToken cancellationToken)
    {
        if (candidateAccountIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var busy = await db.Deliveries.IgnoreQueryFilters()
            .Where(d => candidateAccountIds.Contains(d.CourierAccountId) && d.Status != DeliveryStatus.Delivered)
            .Select(d => d.CourierAccountId)
            .Distinct()
            .ToListAsync(cancellationToken);
        return busy.ToHashSet();
    }

    public Task<bool> HasActiveDeliveryAsync(Guid courierAccountId, CancellationToken cancellationToken) =>
        db.Deliveries.IgnoreQueryFilters()
            .AnyAsync(d => d.CourierAccountId == courierAccountId && d.Status != DeliveryStatus.Delivered, cancellationToken);

    public Task<Domain.Delivery?> GetActiveNetworkDeliveryForCourierAsync(Guid courierAccountId, CancellationToken cancellationToken) =>
        db.Deliveries.IgnoreQueryFilters()
            .Where(d => d.CourierAccountId == courierAccountId && d.Mode == DeliveryMode.MawiNetwork && d.Status != DeliveryStatus.Delivered)
            .OrderByDescending(d => d.AssignedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<Domain.Delivery>> ListCompletedNetworkDeliveriesForCourierAsync(Guid courierAccountId, int limit, CancellationToken cancellationToken) =>
        await db.Deliveries.IgnoreQueryFilters()
            .AsNoTracking()
            .Where(d => d.CourierAccountId == courierAccountId && d.Mode == DeliveryMode.MawiNetwork && d.Status == DeliveryStatus.Delivered)
            .OrderByDescending(d => d.DeliveredAt)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public void AddJob(DispatchJob job) => db.DispatchJobs.Add(job);

    public void AddOffer(DispatchOffer offer) => db.DispatchOffers.Add(offer);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

/// <summary>Avança ofertas expiradas (30s) e aciona NoCourierFound em 10 min (RN-LOG-05).</summary>
internal sealed class DispatchTimeoutJob(IServiceScopeFactory scopes, ILogger<DispatchTimeoutJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new ProcessDispatchTimeoutsCommand(), stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Falha na rotina de expiração de ofertas da Rede MAWI");
            }
        }
    }
}

internal sealed class DeliveryDbContextDesignFactory : IDesignTimeDbContextFactory<DeliveryDbContext>
{
    public DeliveryDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection().AddMarketInfrastructure().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<DeliveryDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", DeliveryModuleInfo.Schema).UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new DeliveryDbContext(options, services);
    }
}

/// <summary>Retenção de 30 dias das posições (RN-DLV1-03), uma vez por hora.</summary>
internal sealed class PositionRetentionJob(IServiceScopeFactory scopes, ILogger<PositionRetentionJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new PurgePositionsCommand(), stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Falha na retenção de posições de entregador");
            }
        }
    }
}
