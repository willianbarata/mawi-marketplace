using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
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
using Mawi.Market.Modules.Payments.Application;
using Mawi.Market.Modules.Payments.Contracts;
using Mawi.Market.Modules.Payments.Domain;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Idempotency;
using Mawi.Market.Web.Modules;
using Mawi.Market.Web.Sellers;

namespace Mawi.Market.Modules.Payments.Infrastructure;

/// <summary>Pagamentos do pedido com split (SPEC-PAY-001). PSP simulado até o ADR-005.</summary>
public sealed class PaymentsModule : IModule, IModuleMigrator
{
    public const string SignatureHeader = "X-Mawi-Signature";

    public string Code => PaymentsModuleInfo.Code;

    public bool IsCore => true;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<PaymentsDbContext>(
            PaymentsModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);
        var options = configuration.GetSection(PaymentsOptions.Section).Get<PaymentsOptions>() ?? new PaymentsOptions();
        if (!string.Equals(options.Provider, "simulated", StringComparison.OrdinalIgnoreCase))
        {
            // PSP ainda não escolhido (ADR-005, F0-PR-05).
            throw new NotSupportedException($"PSP '{options.Provider}' ainda não implementado (ADR-005).");
        }

        services.AddSingleton(options);
        services.AddSingleton<SimulatedGateway>();
        services.AddSingleton<IPaymentGateway>(sp => sp.GetRequiredService<SimulatedGateway>());
        services.AddScoped<IPaymentsStore, PaymentsStore>();
        services.AddScoped<Confirmation>();
        services.AddScoped<Refunds>();
        services.AddScoped<IOrderSettlement, OrderSettlement>();
        services.AddScoped<IPaymentsReconciliation, PaymentsReconciliation>();
        services.AddScoped<IPaymentRefunds, PaymentRefunds>();
        services.AddHandlersFromAssembly(typeof(PaymentsOptions).Assembly);
        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<PaymentsDbContext>>();
            services.AddSingleton<IHostedService, PaymentExpirationJob>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        var me = api.MapGroup("/me/orders").WithTags("MyOrders").RequireAuthorization();

        me.MapPost("/{id:guid}/payment", async (Guid id, StartPaymentBody? body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new StartPaymentCommand(id, body?.CardToken), ct)).ToCreated(p => $"/api/v1/me/orders/{id}/payment"))
            .WithIdempotency()
            .Produces<PaymentDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("StartPayment");

        me.MapGet("/{id:guid}/payment", async (Guid id, IDispatcher d, CancellationToken ct) => (await d.Send(new GetPaymentQuery(id), ct)).ToHttp())
            .Produces<PaymentDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetPayment");

        var checkouts = api.MapGroup("/me/checkouts").WithTags("MyOrders").RequireAuthorization();

        checkouts.MapPost("/{checkoutId:guid}/payment", async (Guid checkoutId, StartPaymentBody? body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new StartCheckoutPaymentCommand(checkoutId, body?.CardToken), ct)).ToCreated(p => $"/api/v1/me/checkouts/{checkoutId}/payment"))
            .WithIdempotency()
            .Produces<CheckoutPaymentDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("StartCheckoutPayment");

        checkouts.MapGet("/{checkoutId:guid}/payment", async (Guid checkoutId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new GetCheckoutPaymentQuery(checkoutId), ct)).ToHttp())
            .Produces<CheckoutPaymentDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetCheckoutPayment");

        api.MapPost("/webhooks/payments/{provider}", async (string provider, HttpRequest request, IDispatcher d, CancellationToken ct) =>
            {
                using var reader = new StreamReader(request.Body, Encoding.UTF8);
                var body = await reader.ReadToEndAsync(ct);
                var result = await d.Send(new HandleWebhookCommand(body, request.Headers[SignatureHeader].ToString()), ct);
                return result.IsSuccess ? Results.Ok() : ResultExtensions.Problem(result.Error);
            })
            .WithTags("Webhooks")
            .AllowAnonymous()
            .ExcludeFromDescription()
            .WithName("PaymentWebhook");

        api.MapPost("/admin/orders/{id:guid}/refunds", async (Guid id, RefundBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new AdminRefundCommand(id, body.AmountCents, body.Reason), ct)).ToHttp())
            .WithTags("Backoffice")
            .RequirePermission(PaymentsPermissions.Refund)
            .Produces<PaymentDto>()
            .ProducesValidationProblem()
            .WithName("RefundOrder");

        api.MapGet("/seller/payouts", async (IDispatcher d, CancellationToken ct) => (await d.Send(new GetPayoutsQuery(), ct)).ToHttp())
            .WithTags("Store")
            .RequireSeller()
            .Produces<PayoutsDto>()
            .WithName("GetSellerPayouts");

        if (!api.ServiceProvider.GetRequiredService<IHostEnvironment>().IsProduction())
        {
            // Só fora de produção: "pagar" o Pix no PSP simulado, que manda o webhook assinado como o PSP real faria.
            api.MapPost("/dev/payments/{paymentId:guid}/pay", async (Guid paymentId, SimulatedGateway gateway, IDispatcher d, CancellationToken ct) =>
                {
                    var webhook = gateway.Settle(paymentId, ProviderStatus.Paid);
                    if (webhook is null)
                    {
                        return Results.NotFound();
                    }

                    var result = await d.Send(new HandleWebhookCommand(webhook.Value.Body, webhook.Value.Signature), ct);
                    return result.IsSuccess ? Results.NoContent() : ResultExtensions.Problem(result.Error);
                })
                .WithTags("Dev")
                .AllowAnonymous()
                .ExcludeFromDescription()
                .WithName("SimulatePixPaid");
        }
    }

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<PaymentsDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}

public sealed record StartPaymentBody(string? CardToken);

public sealed record RefundBody(long AmountCents, string Reason);

/// <summary>
/// PSP SIMULADO (dev e testes): guarda as cobranças em memória, aprova o cartão "tok_approved" e recusa "tok_declined",
/// e assina os webhooks com HMAC-SHA256 do corpo (mesmo formato que o adaptador real vai traduzir).
/// </summary>
public sealed class SimulatedGateway(PaymentsOptions options, Mawi.Market.SharedKernel.Time.IClock clock) : IPaymentGateway
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly ConcurrentDictionary<string, string> _status = new();
    private readonly ConcurrentDictionary<Guid, string> _byPayment = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _expiry = new();

    public string Name => "simulated";

    public IReadOnlyList<(string ProviderId, long Amount, SplitPart Split)> RefundsMade => _refunds.ToList();

    private readonly ConcurrentQueue<(string, long, SplitPart)> _refunds = new();

    public Task<PixCharge> CreatePixAsync(Guid paymentId, long amountCents, SplitPart split, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        var id = $"sim_pix_{paymentId:N}";
        _status[id] = ProviderStatus.Pending;
        _byPayment[paymentId] = id;
        _expiry[id] = expiresAt;
        var code = $"00020126580014br.gov.bcb.pix0136{paymentId}5204000053039865405{amountCents / 100m:0.00}5802BR5904MAWI6009SAO PAULO62070503***6304SIMU";
        return Task.FromResult(new PixCharge(id, code, expiresAt));
    }

    public Task<CardCharge> ChargeCardAsync(Guid paymentId, string cardToken, long amountCents, SplitPart split, CancellationToken cancellationToken)
    {
        var id = $"sim_card_{paymentId:N}";
        var approved = cardToken != "tok_declined";
        _status[id] = approved ? ProviderStatus.Paid : ProviderStatus.Failed;
        _byPayment[paymentId] = id;
        return Task.FromResult(new CardCharge(id, approved));
    }

    public Task<PixCharge> CreateMultiPixAsync(Guid chargeId, long totalAmountCents, IReadOnlyList<SellerSplitPart> splits, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        var id = $"sim_mpix_{chargeId:N}";
        _status[id] = ProviderStatus.Pending;
        _byPayment[chargeId] = id;
        _expiry[id] = expiresAt;
        var code = $"00020126580014br.gov.bcb.pix0136{chargeId}5204000053039865405{totalAmountCents / 100m:0.00}5802BR5904MAWI6009SAO PAULO62070503***6304MSIM";
        return Task.FromResult(new PixCharge(id, code, expiresAt));
    }

    public Task<CardCharge> ChargeMultiCardAsync(Guid chargeId, string cardToken, long totalAmountCents, IReadOnlyList<SellerSplitPart> splits, CancellationToken cancellationToken)
    {
        var id = $"sim_mcard_{chargeId:N}";
        var approved = cardToken != "tok_declined";
        _status[id] = approved ? ProviderStatus.Paid : ProviderStatus.Failed;
        _byPayment[chargeId] = id;
        return Task.FromResult(new CardCharge(id, approved));
    }

    public Task<string> RefundAsync(string providerPaymentId, long amountCents, SplitPart split, CancellationToken cancellationToken)
    {
        _refunds.Enqueue((providerPaymentId, amountCents, split));
        return Task.FromResult($"sim_ref_{Guid.CreateVersion7():N}");
    }

    public Task<string> GetStatusAsync(string providerPaymentId, CancellationToken cancellationToken)
    {
        var status = _status.GetValueOrDefault(providerPaymentId, ProviderStatus.Expired);
        if (status == ProviderStatus.Pending && _expiry.TryGetValue(providerPaymentId, out var expires) && clock.UtcNow >= expires)
        {
            status = _status[providerPaymentId] = ProviderStatus.Expired;
        }

        return Task.FromResult(status);
    }

    public bool VerifySignature(string body, string? signature) =>
        signature is not null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign(body)), Encoding.ASCII.GetBytes(signature));

    /// <summary>Muda o status no "PSP" e devolve o webhook assinado que ele enviaria.</summary>
    public (string Body, string Signature)? Settle(Guid paymentId, string status)
    {
        if (!_byPayment.TryGetValue(paymentId, out var id))
        {
            return null;
        }

        _status[id] = status;
        var body = JsonSerializer.Serialize(new WebhookEvent($"evt_{Guid.CreateVersion7():N}", $"payment.{status}", id), Json);
        return (body, Sign(body));
    }

    public string Sign(string body) => Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.WebhookSecret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
}

/// <summary>Schema "payments" (SPEC-PAY-001 §6.4). Valores em centavos.</summary>
public sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services)
{
    public override string Schema => PaymentsModuleInfo.Schema;

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<CheckoutCharge> CheckoutCharges => Set<CheckoutCharge>();

    public DbSet<SellerDebit> Debits => Set<SellerDebit>();

    public DbSet<ProcessedWebhook> Webhooks => Set<ProcessedWebhook>();
}

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("payments");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Method).HasMaxLength(20);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
        builder.Property(x => x.Provider).HasMaxLength(30);
        builder.Property(x => x.ProviderPaymentId).HasMaxLength(100);
        builder.Property(x => x.PixCode).HasMaxLength(500);
        builder.Property(x => x.FailureReason).HasMaxLength(200);
        builder.Property(x => x.Refunds)
            .HasConversion(v => JsonSerializer.Serialize(v, Json), s => JsonSerializer.Deserialize<List<Refund>>(s, Json)!, new ValueComparer<List<Refund>>(
                (a, b) => JsonSerializer.Serialize(a, Json) == JsonSerializer.Serialize(b, Json),
                v => JsonSerializer.Serialize(v, Json).GetHashCode(StringComparison.Ordinal),
                v => v.ToList()))
            .HasColumnType("jsonb");
        builder.Ignore(x => x.SellerNetCents);
        builder.Ignore(x => x.RefundedCents);
        builder.HasIndex(x => x.OrderId);
        builder.HasIndex(x => x.CheckoutId);
        builder.HasIndex(x => x.ProviderPaymentId).IsUnique().HasFilter("checkout_id IS NULL");
        builder.HasIndex(x => new { x.Status, x.ExpiresAt });
    }
}

internal sealed class CheckoutChargeConfiguration : IEntityTypeConfiguration<CheckoutCharge>
{
    public void Configure(EntityTypeBuilder<CheckoutCharge> builder)
    {
        builder.ToTable("checkout_charges");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Method).HasMaxLength(20);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
        builder.Property(x => x.Provider).HasMaxLength(30);
        builder.Property(x => x.ProviderPaymentId).HasMaxLength(100);
        builder.Property(x => x.PixCode).HasMaxLength(500);
        builder.Property(x => x.FailureReason).HasMaxLength(200);
        builder.HasIndex(x => x.CheckoutId);
        builder.HasIndex(x => x.ProviderPaymentId).IsUnique();
        builder.HasIndex(x => new { x.Status, x.ExpiresAt });
    }
}

internal sealed class SellerDebitConfiguration : IEntityTypeConfiguration<SellerDebit>
{
    public void Configure(EntityTypeBuilder<SellerDebit> builder)
    {
        builder.ToTable("seller_debits");
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => x.OrderId).IsUnique();
    }
}

internal sealed class ProcessedWebhookConfiguration : IEntityTypeConfiguration<ProcessedWebhook>
{
    public void Configure(EntityTypeBuilder<ProcessedWebhook> builder)
    {
        builder.ToTable("processed_webhooks");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(150);
    }
}

internal sealed class PaymentsStore(PaymentsDbContext db) : IPaymentsStore
{
    public Task<Payment?> LatestForOrderAsync(Guid orderId, CancellationToken cancellationToken) =>
        db.Payments.IgnoreQueryFilters().Where(p => p.OrderId == orderId).OrderByDescending(p => p.CreatedAt).FirstOrDefaultAsync(cancellationToken);

    public Task<Payment?> ByProviderIdAsync(string providerPaymentId, CancellationToken cancellationToken) =>
        db.Payments.IgnoreQueryFilters().SingleOrDefaultAsync(p => p.ProviderPaymentId == providerPaymentId && p.CheckoutId == null, cancellationToken);

    public Task<Payment?> GetOfAnyAsync(Guid paymentId, CancellationToken cancellationToken) =>
        db.Payments.IgnoreQueryFilters().SingleOrDefaultAsync(p => p.Id == paymentId, cancellationToken);

    public async Task<IReadOnlyList<Payment>> ListPendingExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.Payments.IgnoreQueryFilters().Where(p => p.CheckoutId == null && p.Status == PaymentStatus.Pending && p.ExpiresAt != null && p.ExpiresAt <= now).Take(200).ToListAsync(cancellationToken);

    public Task<CheckoutCharge?> LatestChargeForCheckoutAsync(Guid checkoutId, CancellationToken cancellationToken) =>
        db.CheckoutCharges.Where(c => c.CheckoutId == checkoutId).OrderByDescending(c => c.CreatedAt).FirstOrDefaultAsync(cancellationToken);

    public Task<CheckoutCharge?> ChargeByProviderIdAsync(string providerPaymentId, CancellationToken cancellationToken) =>
        db.CheckoutCharges.SingleOrDefaultAsync(c => c.ProviderPaymentId == providerPaymentId, cancellationToken);

    public async Task<IReadOnlyList<CheckoutCharge>> ListPendingExpiredChargesAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.CheckoutCharges.Where(c => c.Status == PaymentStatus.Pending && c.ExpiresAt != null && c.ExpiresAt <= now).Take(200).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Payment>> ListForCheckoutAsync(Guid checkoutId, CancellationToken cancellationToken) =>
        await db.Payments.IgnoreQueryFilters().Where(p => p.CheckoutId == checkoutId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Payment>> ListSellerPaymentsAsync(CancellationToken cancellationToken) =>
        await db.Payments.OrderByDescending(p => p.CreatedAt).Take(500).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<SellerDebit>> ListSellerDebitsAsync(CancellationToken cancellationToken) =>
        await db.Debits.OrderByDescending(d => d.CreatedAt).Take(500).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Payment>> ListPaymentsBySellerAsync(Guid sellerId, CancellationToken cancellationToken) =>
        await db.Payments.IgnoreQueryFilters().AsNoTracking().Where(p => p.SellerId == sellerId && p.ConfirmedAt != null).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<SellerDebit>> ListDebitsBySellerInRangeAsync(Guid sellerId, DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken) =>
        await db.Debits.IgnoreQueryFilters().AsNoTracking().Where(d => d.SellerId == sellerId && d.CreatedAt >= fromUtc && d.CreatedAt < toUtc).ToListAsync(cancellationToken);

    public Task<bool> DebitExistsAsync(Guid orderId, CancellationToken cancellationToken) => db.Debits.IgnoreQueryFilters().AnyAsync(d => d.OrderId == orderId, cancellationToken);

    public async Task<bool> TryMarkWebhookAsync(string eventId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (await db.Webhooks.AnyAsync(w => w.Id == eventId, cancellationToken))
        {
            return false;
        }

        db.Webhooks.Add(new ProcessedWebhook(eventId, now));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            // Mesmo evento chegando em paralelo: a chave primária garante um único efeito.
            db.ChangeTracker.Clear();
            return false;
        }
    }

    public void Add(Payment payment) => db.Payments.Add(payment);

    public void Add(CheckoutCharge charge) => db.CheckoutCharges.Add(charge);

    public void Add(SellerDebit debit) => db.Debits.Add(debit);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

internal sealed class PaymentsDbContextDesignFactory : IDesignTimeDbContextFactory<PaymentsDbContext>
{
    public PaymentsDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection().AddMarketInfrastructure().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<PaymentsDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", PaymentsModuleInfo.Schema).UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new PaymentsDbContext(options, services);
    }
}

/// <summary>Pix vencido (RN-PAY-05) a cada minuto.</summary>
internal sealed class PaymentExpirationJob(IServiceScopeFactory scopes, ILogger<PaymentExpirationJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new ProcessPaymentExpirationsCommand(), stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Falha na rotina de vencimento do Pix");
            }
        }
    }
}
