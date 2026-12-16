using System.Security.Cryptography;
using System.Text;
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
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Infrastructure;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Finance.Application;
using Mawi.Market.Modules.Finance.Contracts;
using Mawi.Market.Modules.Finance.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Idempotency;
using Mawi.Market.Web.Modules;
using Mawi.Market.Web.Sellers;

namespace Mawi.Market.Modules.Finance.Infrastructure;

/// <summary>Financeiro da loja: extrato, débitos, ajustes auditados, CSV e NFS-e simulada (SPEC-FIN-001).</summary>
public sealed class FinanceModule : IModule, IModuleMigrator
{
    public string Code => FinanceModuleInfo.Code;

    public bool IsCore => true;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<FinanceDbContext>(
            FinanceModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);

        var options = configuration.GetSection(FinanceOptions.Section).Get<FinanceOptions>() ?? new FinanceOptions();
        if (!string.Equals(options.InvoiceProvider, "simulated", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException($"Provedor fiscal de NFS-e '{options.InvoiceProvider}' ainda não implementado (SPEC-FIN-001).");
        }

        services.AddSingleton(options);
        services.AddSingleton<IInvoiceIssuer, SimulatedInvoiceIssuer>();
        services.AddScoped<IFinanceStore, FinanceStore>();
        services.AddScoped<IFinancePartnerGateway, FinancePartnerGateway>();
        services.AddHandlersFromAssembly(typeof(IFinanceStore).Assembly);
        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<FinanceDbContext>>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        var seller = api.MapGroup("/seller/finance").WithTags("SellerFinance").RequireSeller();

        seller.MapGet("/statement", async (string? month, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new GetSellerStatementQuery(month), ct)).ToHttp())
            .Produces<SellerStatementDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("GetSellerFinanceStatement");

        seller.MapGet("/statement.csv", async (string? month, IDispatcher d, CancellationToken ct) =>
            {
                var result = await d.Send(new ExportSellerStatementCsvQuery(month), ct);
                return result.IsSuccess
                    ? Results.File(result.Value.Content, "text/csv; charset=utf-8", result.Value.FileName)
                    : ResultExtensions.Problem(result.Error);
            })
            .Produces(StatusCodes.Status200OK, contentType: "text/csv")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("ExportSellerFinanceCsv");

        seller.MapGet("/invoices", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListSellerInvoicesQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<CommissionInvoiceDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("ListSellerFinanceInvoices");

        var admin = api.MapGroup("/admin/finance").WithTags("BackofficeFinance");

        admin.MapGet("/adjustments", async (string? status, Guid? sellerId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListAdminAdjustmentsQuery(status, sellerId), ct)).ToHttp())
            .RequirePermission(FinancePermissions.Read)
            .Produces<IReadOnlyList<ManualAdjustmentDto>>()
            .WithName("ListAdminFinanceAdjustments");

        admin.MapPost("/adjustments", async (RequestAdjustmentBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new RequestManualAdjustmentCommand(body.SellerId, body.Kind, body.AppliesToCommission, body.AmountCents, body.Reason, body.YearMonth), ct))
                .ToCreated(a => $"/api/v1/admin/finance/adjustments/{a.Id}"))
            .RequirePermission(FinancePermissions.Adjust)
            .WithIdempotency()
            .Produces<ManualAdjustmentDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .WithName("RequestAdminFinanceAdjustment");

        admin.MapPost("/adjustments/{id:guid}/approve", async (Guid id, ReviewAdjustmentBody? body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ReviewManualAdjustmentCommand(id, Approve: true, body?.Note), ct)).ToHttp())
            .RequirePermission(FinancePermissions.Approve)
            .Produces<ManualAdjustmentDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("ApproveAdminFinanceAdjustment");

        admin.MapPost("/adjustments/{id:guid}/reject", async (Guid id, ReviewAdjustmentBody? body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ReviewManualAdjustmentCommand(id, Approve: false, body?.Note), ct)).ToHttp())
            .RequirePermission(FinancePermissions.Approve)
            .Produces<ManualAdjustmentDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("RejectAdminFinanceAdjustment");

        admin.MapGet("/debits", async (Guid? sellerId, bool? onlyOpen, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListAdminDebitsQuery(sellerId, onlyOpen ?? true), ct)).ToHttp())
            .RequirePermission(FinancePermissions.Read)
            .Produces<IReadOnlyList<DebitControlDto>>()
            .WithName("ListAdminFinanceDebits");

        admin.MapPost("/debits/{id:guid}/settle", async (Guid id, SettleDebitBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new SettleSellerDebitCommand(id, body.Reference), ct)).ToHttp())
            .RequirePermission(FinancePermissions.Adjust)
            .Produces<DebitControlDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("SettleAdminFinanceDebit");

        admin.MapPost("/invoices/issue", async (IssueInvoiceBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new IssueCommissionInvoiceCommand(body.SellerId, body.YearMonth), ct)).ToHttp())
            .RequirePermission(FinancePermissions.Approve)
            .Produces<CommissionInvoiceDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("IssueAdminCommissionInvoice");

        admin.MapGet("/reconciliation", async (Guid sellerId, string? month, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ReconcileMonthQuery(sellerId, month), ct)).ToHttp())
            .RequirePermission(FinancePermissions.Read)
            .Produces<ReconciliationDto>()
            .ProducesValidationProblem()
            .WithName("ReconcileAdminFinanceMonth");
    }

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<FinanceDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}

public sealed record RequestAdjustmentBody(Guid SellerId, string Kind, bool AppliesToCommission, long AmountCents, string Reason, string? YearMonth);

public sealed record ReviewAdjustmentBody(string? Note);

public sealed record SettleDebitBody(string Reference);

public sealed record IssueInvoiceBody(Guid SellerId, string? YearMonth);

/// <summary>Adaptador simulado de NFS-e da comissão (dev/testes) até escolha do provedor fiscal real (docs/03 §4).</summary>
internal sealed class SimulatedInvoiceIssuer : IInvoiceIssuer
{
    public string ProviderName => "simulated";

    public Task<InvoiceIssueResult> IssueAsync(InvoiceIssueRequest request, CancellationToken cancellationToken)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{request.SellerId:N}:{request.YearMonth}:{request.CommissionBaseCents}")));
        var compactMonth = request.YearMonth.Replace("-", string.Empty);
        var number = $"SIM-{compactMonth}-{hash[..6]}";
        var code = $"VER-{hash[6..14]}";
        return Task.FromResult(new InvoiceIssueResult(ProviderName, number, code, PdfUrl: null));
    }
}

/// <summary>Schema "finance" (SPEC-FIN-001 §6.4). Valores em centavos.</summary>
public sealed class FinanceDbContext(DbContextOptions<FinanceDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services)
{
    public override string Schema => FinanceModuleInfo.Schema;

    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();

    public DbSet<OnDeliveryDebitControl> OnDeliveryDebits => Set<OnDeliveryDebitControl>();

    public DbSet<ManualAdjustment> ManualAdjustments => Set<ManualAdjustment>();

    public DbSet<CommissionInvoice> CommissionInvoices => Set<CommissionInvoice>();
}

internal sealed class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> builder)
    {
        builder.ToTable("ledger_entries");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
        builder.Property(x => x.PaymentMethod).HasMaxLength(30);
        builder.Property(x => x.SourceKey).HasMaxLength(120);
        builder.Property(x => x.YearMonth).HasMaxLength(7);
        builder.Property(x => x.Description).HasMaxLength(300);
        builder.HasIndex(x => x.SourceKey).IsUnique();
        builder.HasIndex(x => new { x.SellerId, x.YearMonth, x.OccurredAt });
        builder.HasIndex(x => x.OrderId);
    }
}

internal sealed class OnDeliveryDebitControlConfiguration : IEntityTypeConfiguration<OnDeliveryDebitControl>
{
    public void Configure(EntityTypeBuilder<OnDeliveryDebitControl> builder)
    {
        builder.ToTable("on_delivery_debits");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.SettlementReference).HasMaxLength(120);
        builder.HasIndex(x => x.SourceDebitId).IsUnique();
        builder.HasIndex(x => new { x.SellerId, x.Status });
    }
}

internal sealed class ManualAdjustmentConfiguration : IEntityTypeConfiguration<ManualAdjustment>
{
    public void Configure(EntityTypeBuilder<ManualAdjustment> builder)
    {
        builder.ToTable("manual_adjustments");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
        builder.Property(x => x.YearMonth).HasMaxLength(7);
        builder.Property(x => x.Reason).HasMaxLength(300);
        builder.Property(x => x.ReviewNote).HasMaxLength(300);
        builder.HasIndex(x => new { x.Status, x.RequestedAt });
    }
}

internal sealed class CommissionInvoiceConfiguration : IEntityTypeConfiguration<CommissionInvoice>
{
    public void Configure(EntityTypeBuilder<CommissionInvoice> builder)
    {
        builder.ToTable("commission_invoices");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.YearMonth).HasMaxLength(7);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Provider).HasMaxLength(30);
        builder.Property(x => x.InvoiceNumber).HasMaxLength(60);
        builder.Property(x => x.VerificationCode).HasMaxLength(60);
        builder.Property(x => x.PdfUrl).HasMaxLength(500);
        builder.HasIndex(x => new { x.SellerId, x.YearMonth }).IsUnique();
    }
}

internal sealed class FinanceStore(FinanceDbContext db) : IFinanceStore
{
    public Task<bool> LedgerExistsBySourceKeyAsync(string sourceKey, CancellationToken cancellationToken) =>
        db.LedgerEntries.IgnoreQueryFilters().AnyAsync(e => e.SourceKey == sourceKey, cancellationToken);

    public async Task<IReadOnlyList<LedgerEntry>> ListSellerEntriesAsync(string yearMonth, CancellationToken cancellationToken) =>
        await db.LedgerEntries.AsNoTracking()
            .Where(e => e.YearMonth == yearMonth)
            .OrderByDescending(e => e.OccurredAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<LedgerEntry>> ListEntriesBySellerAndMonthAsync(Guid sellerId, string yearMonth, CancellationToken cancellationToken) =>
        await db.LedgerEntries.IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.SellerId == sellerId && e.YearMonth == yearMonth)
            .OrderByDescending(e => e.OccurredAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OnDeliveryDebitControl>> ListSellerOpenDebitsAsync(CancellationToken cancellationToken) =>
        await db.OnDeliveryDebits.AsNoTracking()
            .Where(d => d.Status == DebitStatus.Open)
            .OrderByDescending(d => d.RecordedAt)
            .ToListAsync(cancellationToken);

    public Task<bool> DebitControlExistsAsync(Guid sourceDebitId, CancellationToken cancellationToken) =>
        db.OnDeliveryDebits.IgnoreQueryFilters().AnyAsync(d => d.SourceDebitId == sourceDebitId, cancellationToken);

    public Task<OnDeliveryDebitControl?> GetDebitControlOfAnyAsync(Guid debitId, CancellationToken cancellationToken) =>
        db.OnDeliveryDebits.IgnoreQueryFilters().SingleOrDefaultAsync(d => d.Id == debitId, cancellationToken);

    public async Task<IReadOnlyList<OnDeliveryDebitControl>> ListAdminDebitsAsync(Guid? sellerId, bool onlyOpen, int take, CancellationToken cancellationToken)
    {
        var query = db.OnDeliveryDebits.IgnoreQueryFilters().AsNoTracking();
        if (sellerId is { } sid)
        {
            query = query.Where(d => d.SellerId == sid);
        }

        if (onlyOpen)
        {
            query = query.Where(d => d.Status == DebitStatus.Open);
        }

        return await query.OrderByDescending(d => d.RecordedAt).Take(take).ToListAsync(cancellationToken);
    }

    public Task<ManualAdjustment?> GetAdjustmentOfAnyAsync(Guid adjustmentId, CancellationToken cancellationToken) =>
        db.ManualAdjustments.IgnoreQueryFilters().SingleOrDefaultAsync(a => a.Id == adjustmentId, cancellationToken);

    public async Task<IReadOnlyList<ManualAdjustment>> ListAdminAdjustmentsAsync(AdjustmentStatus? status, Guid? sellerId, int take, CancellationToken cancellationToken)
    {
        var query = db.ManualAdjustments.IgnoreQueryFilters().AsNoTracking();
        if (status is { } s)
        {
            query = query.Where(a => a.Status == s);
        }

        if (sellerId is { } sid)
        {
            query = query.Where(a => a.SellerId == sid);
        }

        return await query.OrderByDescending(a => a.RequestedAt).Take(take).ToListAsync(cancellationToken);
    }

    public Task<CommissionInvoice?> GetInvoiceAsync(Guid sellerId, string yearMonth, CancellationToken cancellationToken) =>
        db.CommissionInvoices.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(i => i.SellerId == sellerId && i.YearMonth == yearMonth, cancellationToken);

    public async Task<IReadOnlyList<CommissionInvoice>> ListSellerInvoicesAsync(CancellationToken cancellationToken) =>
        await db.CommissionInvoices.AsNoTracking()
            .OrderByDescending(i => i.YearMonth)
            .ToListAsync(cancellationToken);

    public void Add(LedgerEntry entry) => db.LedgerEntries.Add(entry);

    public void Add(OnDeliveryDebitControl debit) => db.OnDeliveryDebits.Add(debit);

    public void Add(ManualAdjustment adjustment) => db.ManualAdjustments.Add(adjustment);

    public void Add(CommissionInvoice invoice) => db.CommissionInvoices.Add(invoice);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

internal sealed class FinancePartnerGateway(IFinanceStore store, ISellerContextSetter scope, IClock clock) : IFinancePartnerGateway
{
    public async Task<Result<PartnerFinanceStatementSnapshot>> GetStatementAsync(Guid sellerId, string? yearMonth, CancellationToken cancellationToken)
    {
        var period = FinancePeriod.ParseRange(yearMonth, clock.UtcNow);
        if (period.IsFailure)
        {
            return period.Error;
        }

        scope.SetSeller(sellerId);
        var month = period.Value.Normalized;
        var entries = await store.ListSellerEntriesAsync(month, cancellationToken);
        var openDebits = await store.ListSellerOpenDebitsAsync(cancellationToken);
        var summary = StatementSummary.Compute(entries, openDebits.Sum(d => d.AmountCents));

        return new PartnerFinanceStatementSnapshot(
            month,
            summary.GrossCents,
            summary.RefundedGrossCents,
            summary.CommissionCents,
            summary.NetCents,
            summary.OpenDebitCents,
            entries.Select(e => new PartnerLedgerEntrySnapshot(
                e.Id,
                e.OrderId,
                e.OrderNumber,
                FinanceMap.Entry(e).Kind,
                e.PaymentMethod,
                e.GrossCents,
                e.CommissionCents,
                e.ProcessingFeeCents,
                e.DiscountCents,
                e.NetCents,
                e.Description,
                e.OccurredAt)).ToList());
    }
}

internal sealed class FinanceDbContextDesignFactory : IDesignTimeDbContextFactory<FinanceDbContext>
{
    public FinanceDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection().AddMarketInfrastructure().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<FinanceDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", FinanceModuleInfo.Schema).UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new FinanceDbContext(options, services);
    }
}
