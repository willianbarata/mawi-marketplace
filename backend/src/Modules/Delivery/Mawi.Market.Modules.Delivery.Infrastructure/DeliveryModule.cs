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
        services.AddScoped<IDeliveryStore, DeliveryStore>();
        services.AddScoped<IDeliveryReviews, DeliveryReviews>();
        services.AddHandlersFromAssembly(typeof(IDeliveryStore).Assembly);
        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<DeliveryDbContext>>();
            services.AddSingleton<IHostedService, PositionRetentionJob>();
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

/// <summary>Corpo das ações do entregador (cada uma usa só os seus campos).</summary>
public sealed record CourierBody(double? Latitude, double? Longitude, string? Code, string? Justification, string? Cylinder, bool? DocumentOk);

/// <summary>Schema "delivery" (SPEC-DLV-001 §6.4).</summary>
public sealed class DeliveryDbContext(DbContextOptions<DeliveryDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services)
{
    public override string Schema => DeliveryModuleInfo.Schema;

    public DbSet<Domain.Delivery> Deliveries => Set<Domain.Delivery>();

    public DbSet<CourierPosition> Positions => Set<CourierPosition>();
}

internal sealed class DeliveryConfiguration : IEntityTypeConfiguration<Domain.Delivery>
{
    public void Configure(EntityTypeBuilder<Domain.Delivery> builder)
    {
        builder.ToTable("deliveries");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Cylinder).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Justification).HasMaxLength(300);
        builder.Property(x => x.ProofPhotoKey).HasMaxLength(200);
        builder.Ignore(x => x.CodeLocked);
        builder.HasIndex(x => x.OrderId).IsUnique();
        builder.HasIndex(x => new { x.CourierAccountId, x.Status });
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
