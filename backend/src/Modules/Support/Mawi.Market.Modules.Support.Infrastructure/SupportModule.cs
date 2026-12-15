using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mawi.Market.Application;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Infrastructure;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Payments.Contracts;
using Mawi.Market.Modules.Support.Application;
using Mawi.Market.Modules.Support.Contracts;
using Mawi.Market.Modules.Support.Domain;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Idempotency;
using Mawi.Market.Web.Modules;
using Mawi.Market.Web.Sellers;

namespace Mawi.Market.Modules.Support.Infrastructure;

/// <summary>Suporte: chamados por pedido, SLA 48h e reembolso auditado (SPEC-SUP-001).</summary>
public sealed class SupportModule : IModule, IModuleMigrator
{
    public string Code => SupportModuleInfo.Code;

    public bool IsCore => true;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<SupportDbContext>(
            SupportModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);
        var options = configuration.GetSection(SupportOptions.Section).Get<SupportOptions>() ?? new SupportOptions();
        services.AddSingleton(options);
        services.AddScoped<ISupportStore, SupportStore>();
        services.AddHandlersFromAssembly(typeof(ISupportStore).Assembly);
        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<SupportDbContext>>();
            services.AddSingleton<IHostedService, SupportSlaJob>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        var me = api.MapGroup("/me").WithTags("Support").RequireAuthorization();

        me.MapPost("/orders/{orderId:guid}/support", async (Guid orderId, OpenTicketBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new OpenSupportTicketCommand(orderId, body.Reason, body.Description, body.DisputedCents), ct))
                .ToCreated(t => $"/api/v1/me/support/tickets/{t.Id}"))
            .WithIdempotency()
            .Produces<SupportTicketDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("OpenOrderSupportTicket");

        me.MapGet("/support/tickets", async (Guid? orderId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListMySupportTicketsQuery(orderId), ct)).ToHttp())
            .Produces<IReadOnlyList<SupportTicketSummaryDto>>()
            .WithName("ListMySupportTickets");

        me.MapGet("/support/tickets/{id:guid}", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new GetMySupportTicketQuery(id), ct)).ToHttp())
            .Produces<SupportTicketDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetMySupportTicket");

        me.MapPost("/support/tickets/{id:guid}/messages", async (Guid id, TicketMessageBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new PostCustomerTicketMessageCommand(id, body.Body), ct)).ToHttp())
            .WithIdempotency()
            .Produces<SupportTicketDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("PostCustomerSupportMessage");

        var seller = api.MapGroup("/seller/support").WithTags("SellerSupport").RequireSeller();

        seller.MapGet("/tickets", async (string? status, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListSellerSupportTicketsQuery(status), ct)).ToHttp())
            .Produces<IReadOnlyList<SupportTicketSummaryDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("ListSellerSupportTickets");

        seller.MapGet("/tickets/{id:guid}", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new GetSellerSupportTicketQuery(id), ct)).ToHttp())
            .Produces<SupportTicketDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetSellerSupportTicket");

        seller.MapPost("/tickets/{id:guid}/messages", async (Guid id, TicketMessageBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new PostSellerTicketMessageCommand(id, body.Body), ct)).ToHttp())
            .WithIdempotency()
            .Produces<SupportTicketDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("PostSellerSupportMessage");

        var admin = api.MapGroup("/admin/support").WithTags("BackofficeSupport");

        admin.MapGet("/tickets", async (string? status, Guid? sellerId, bool? breachedOnly, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListAdminSupportTicketsQuery(status, sellerId, breachedOnly ?? false), ct)).ToHttp())
            .RequirePermission(SupportPermissions.Read)
            .Produces<IReadOnlyList<SupportTicketSummaryDto>>()
            .WithName("ListAdminSupportTickets");

        admin.MapGet("/tickets/{id:guid}", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new GetAdminSupportTicketQuery(id), ct)).ToHttp())
            .RequirePermission(SupportPermissions.Read)
            .Produces<SupportTicketDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetAdminSupportTicket");

        admin.MapPost("/tickets/{id:guid}/messages", async (Guid id, AdminMessageBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new PostAdminTicketMessageCommand(id, body.Body, body.Internal), ct)).ToHttp())
            .RequirePermission(SupportPermissions.Manage)
            .WithIdempotency()
            .Produces<SupportTicketDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("PostAdminSupportMessage");

        admin.MapPost("/tickets/{id:guid}/refund", async (Guid id, SupportRefundBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new RefundSupportTicketCommand(id, body.AmountCents, body.Reason, body.CloseTicket), ct)).ToHttp())
            .RequirePermission(SupportPermissions.Manage)
            .RequirePermission(PaymentsPermissions.Refund)
            .WithIdempotency()
            .Produces<SupportTicketDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("RefundAdminSupportTicket");

        admin.MapPost("/tickets/{id:guid}/resolve", async (Guid id, ResolveTicketBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ResolveSupportTicketCommand(id, body.Resolution, body.Note), ct)).ToHttp())
            .RequirePermission(SupportPermissions.Manage)
            .Produces<SupportTicketDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("ResolveAdminSupportTicket");
    }

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<SupportDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}

public sealed record OpenTicketBody(string Reason, string Description, long? DisputedCents);

public sealed record TicketMessageBody(string Body);

public sealed record AdminMessageBody(string Body, bool Internal = false);

public sealed record SupportRefundBody(long AmountCents, string Reason, bool CloseTicket = false);

public sealed record ResolveTicketBody(string Resolution, string? Note);

/// <summary>Schema "support" (SPEC-SUP-001 §6.4).</summary>
public sealed class SupportDbContext(DbContextOptions<SupportDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services)
{
    public override string Schema => SupportModuleInfo.Schema;

    public DbSet<SupportTicket> Tickets => Set<SupportTicket>();
}

internal sealed class SupportTicketConfiguration : IEntityTypeConfiguration<SupportTicket>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<SupportTicket> builder)
    {
        builder.ToTable("tickets");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.SellerName).HasMaxLength(120);
        builder.Property(x => x.CustomerFirstName).HasMaxLength(60);
        builder.Property(x => x.PaymentMethod).HasMaxLength(30);
        builder.Property(x => x.Reason).HasMaxLength(40);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
        builder.Property(x => x.Resolution).HasConversion<string>().HasMaxLength(40);
        builder.Property(x => x.ResolutionNote).HasMaxLength(500);
        builder.Property(x => x.Messages)
            .HasConversion(
                v => JsonSerializer.Serialize(v, Json),
                s => JsonSerializer.Deserialize<List<TicketMessage>>(s, Json) ?? new List<TicketMessage>(),
                new ValueComparer<List<TicketMessage>>(
                    (a, b) => JsonSerializer.Serialize(a, Json) == JsonSerializer.Serialize(b, Json),
                    v => JsonSerializer.Serialize(v, Json).GetHashCode(StringComparison.Ordinal),
                    v => v.ToList()))
            .HasColumnType("jsonb");
        builder.Ignore(x => x.IsActive);
        builder.Ignore(x => x.IsOnlinePayment);
        builder.HasIndex(x => x.OrderId);
        builder.HasIndex(x => new { x.CustomerId, x.OpenedAt });
        builder.HasIndex(x => new { x.SellerId, x.Status, x.OpenedAt });
        builder.HasIndex(x => new { x.Status, x.SellerReplyDueAt });
    }
}

internal sealed class SupportStore(SupportDbContext db) : ISupportStore
{
    private static readonly TicketStatus[] ActiveStatuses = [TicketStatus.Open, TicketStatus.WaitingSeller, TicketStatus.WaitingCustomer];

    public Task<bool> HasActiveForOrderAsync(Guid orderId, CancellationToken cancellationToken) =>
        db.Tickets.IgnoreQueryFilters().AnyAsync(t => t.OrderId == orderId && ActiveStatuses.Contains(t.Status), cancellationToken);

    public Task<SupportTicket?> GetOfAnyAsync(Guid id, CancellationToken cancellationToken) =>
        db.Tickets.IgnoreQueryFilters().SingleOrDefaultAsync(t => t.Id == id, cancellationToken);

    public Task<SupportTicket?> GetSellerTicketAsync(Guid id, CancellationToken cancellationToken) =>
        db.Tickets.SingleOrDefaultAsync(t => t.Id == id, cancellationToken);

    public async Task<IReadOnlyList<SupportTicket>> ListByCustomerAsync(Guid customerId, Guid? orderId, CancellationToken cancellationToken)
    {
        var query = db.Tickets.IgnoreQueryFilters().AsNoTracking().Where(t => t.CustomerId == customerId);
        if (orderId is { } oid)
        {
            query = query.Where(t => t.OrderId == oid);
        }

        return await query.OrderByDescending(t => t.OpenedAt).Take(100).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SupportTicket>> ListSellerTicketsAsync(TicketStatus? status, CancellationToken cancellationToken)
    {
        var query = db.Tickets.AsNoTracking();
        if (status is { } s)
        {
            query = query.Where(t => t.Status == s);
        }

        return await query.OrderByDescending(t => t.OpenedAt).Take(100).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SupportTicket>> ListAdminTicketsAsync(TicketStatus? status, Guid? sellerId, int take, CancellationToken cancellationToken)
    {
        var query = db.Tickets.IgnoreQueryFilters().AsNoTracking();
        if (status is { } s)
        {
            query = query.Where(t => t.Status == s);
        }

        if (sellerId is { } sid)
        {
            query = query.Where(t => t.SellerId == sid);
        }

        return await query.OrderByDescending(t => t.OpenedAt).Take(take).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SupportTicket>> ListExpiredSellerReplyAsync(DateTimeOffset now, int take, CancellationToken cancellationToken) =>
        await db.Tickets.IgnoreQueryFilters()
            .Where(t => ActiveStatuses.Contains(t.Status) && t.SellerRepliedAt == null && t.SellerReplyDueAt <= now)
            .OrderBy(t => t.SellerReplyDueAt)
            .Take(take)
            .ToListAsync(cancellationToken);

    public void Add(SupportTicket ticket) => db.Tickets.Add(ticket);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

internal sealed class SupportDbContextDesignFactory : IDesignTimeDbContextFactory<SupportDbContext>
{
    public SupportDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection().AddMarketInfrastructure().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<SupportDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", SupportModuleInfo.Schema).UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new SupportDbContext(options, services);
    }
}

/// <summary>Rotina de SLA de 48 h sem resposta da loja (RN-SUP-02).</summary>
internal sealed class SupportSlaJob(IServiceScopeFactory scopes, ILogger<SupportSlaJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new ProcessSupportSlaCommand(), stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Falha na rotina de SLA do suporte");
            }
        }
    }
}
