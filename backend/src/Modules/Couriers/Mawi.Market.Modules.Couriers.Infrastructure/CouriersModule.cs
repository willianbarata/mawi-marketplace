using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mawi.Market.Application;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Couriers.Application;
using Mawi.Market.Modules.Couriers.Contracts;
using Mawi.Market.Modules.Couriers.Domain;
using Mawi.Market.Modules.Couriers.Infrastructure.Persistence;
using Mawi.Market.SharedKernel.Time;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Modules;

namespace Mawi.Market.Modules.Couriers.Infrastructure;

/// <summary>Módulo couriers: cadastro de entregadores da Rede MAWI, documentos com validade (RN-LOG-07) e disponibilidade (SPEC-LOG-001).</summary>
public sealed class CouriersModule : IModule, IModuleMigrator
{
    public string Code => CouriersModuleInfo.Code;

    public bool IsCore => false;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<CouriersDbContext>(
            CouriersModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);

        var options = configuration.GetSection(CouriersOptions.Section).Get<CouriersOptions>() ?? new CouriersOptions();
        var walletOptions = configuration.GetSection(CourierWalletOptions.Section).Get<CourierWalletOptions>() ?? new CourierWalletOptions();
        services.AddSingleton(options);
        services.AddSingleton(walletOptions);
        services.AddSingleton<SimulatedCourierPayoutGateway>();
        services.AddSingleton<ICourierPayoutGateway>(sp => sp.GetRequiredService<SimulatedCourierPayoutGateway>());
        services.AddScoped<ICouriersStore, CouriersStore>();
        services.AddScoped<ICourierWalletStore, CourierWalletStore>();
        services.AddScoped<ICourierDirectory, CourierDirectory>();
        services.AddHandlersFromAssembly(typeof(ICouriersStore).Assembly);

        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<CouriersDbContext>>();
            services.AddSingleton<IHostedService, CourierDocumentExpirationJob>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        var courier = api.MapGroup("/courier").WithTags("CourierProfile").RequireAuthorization();

        courier.MapGet("/profile", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new GetMyCourierProfileQuery(), ct)).ToHttp())
            .Produces<CourierProfileDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetMyCourierProfile");

        courier.MapPut("/profile", async (UpsertCourierProfileInput body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new UpsertMyCourierProfileCommand(body), ct)).ToHttp())
            .Produces<CourierProfileDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("UpsertMyCourierProfile");

        courier.MapPost("/documents", async (
                [FromQuery] string kind,
                [FromQuery] DateTimeOffset? expiresAt,
                IFormFile file,
                IDispatcher d,
                CancellationToken ct) =>
            {
                var read = await Files.ReadAsync(file, FileKinds.MaxDocumentBytes, ct);
                if (read.IsFailure)
                {
                    return ResultExtensions.Problem(read.Error);
                }

                var ctType = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType;
                return (await d.Send(new UploadCourierDocumentCommand(kind, read.Value, ctType, expiresAt), ct)).ToHttp();
            })
            .DisableAntiforgery()
            .Accepts<IFormFile>("multipart/form-data")
            .Produces<CourierProfileDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("UploadCourierDocument");

        courier.MapPost("/submit", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new SubmitCourierProfileCommand(), ct)).ToHttp())
            .Produces<CourierProfileDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("SubmitCourierProfile");

        courier.MapPut("/availability", async (CourierAvailabilityBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new SetCourierAvailabilityCommand(body.IsOnline, body.Latitude, body.Longitude), ct)).ToHttp())
            .Produces<CourierProfileDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("SetCourierAvailability");

        courier.MapGet("/indicators", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new GetMyCourierIndicatorsQuery(), ct)).ToHttp())
            .Produces<CourierIndicatorsDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetMyCourierIndicators");

        courier.MapGet("/wallet", async (int? limit, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new GetMyCourierWalletQuery(limit ?? 50), ct)).ToHttp())
            .Produces<CourierWalletDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetMyCourierWallet");

        courier.MapGet("/wallet/withdrawals", async (int? limit, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListMyCourierWithdrawalsQuery(limit ?? 50), ct)).ToHttp())
            .Produces<IReadOnlyList<CourierPayoutDto>>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("ListMyCourierWithdrawals");

        courier.MapPost("/wallet/withdrawals", async (CourierWithdrawalBody body, HttpContext http, IDispatcher d, CancellationToken ct) =>
            {
                var headerKey = http.Request.Headers["Idempotency-Key"].FirstOrDefault();
                var key = !string.IsNullOrWhiteSpace(headerKey) ? headerKey : body.IdempotencyKey ?? string.Empty;
                return (await d.Send(new RequestCourierWithdrawalCommand(body.AmountCents, body.PixKey, key), ct)).ToHttp();
            })
            .Produces<CourierPayoutDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .WithName("RequestCourierWithdrawal");

        var admin = api.MapGroup("/admin/couriers").WithTags("BackofficeCouriers").RequirePermission(CouriersPermissions.Review);

        admin.MapGet("", async (string? status, string? city, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListAdminCouriersQuery(status, city), ct)).ToHttp())
            .Produces<IReadOnlyList<CourierProfileDto>>()
            .WithName("ListAdminCouriers");

        admin.MapGet("/{profileId:guid}/documents/{documentId:guid}", async (Guid profileId, Guid documentId, IDispatcher d, IFileStorage files, HttpContext http, CancellationToken ct) =>
            {
                var key = await d.Send(new GetCourierDocumentFileQuery(profileId, documentId), ct);
                return key.IsFailure ? ResultExtensions.Problem(key.Error) : await Files.ServeAsync(files, key.Value, ct, context: http);
            })
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetCourierDocumentFile");

        admin.MapPost("/{profileId:guid}/approve", async (Guid profileId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ApproveCourierCommand(profileId), ct)).ToHttp())
            .Produces<CourierProfileDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("ApproveCourier");

        admin.MapPost("/{profileId:guid}/reject", async (Guid profileId, CourierReasonBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new RejectCourierCommand(profileId, body.Reason), ct)).ToHttp())
            .Produces<CourierProfileDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("RejectCourier");

        admin.MapPost("/{profileId:guid}/suspend", async (Guid profileId, CourierReasonBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new SuspendCourierCommand(profileId, body.Reason), ct)).ToHttp())
            .RequirePermission(CouriersPermissions.Manage)
            .Produces<CourierProfileDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("SuspendCourier");

        admin.MapPost("/process-expirations", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ProcessCourierExpirationsCommand(), ct)).ToHttp())
            .RequirePermission(CouriersPermissions.Manage)
            .Produces<CourierExpirationsResultDto>()
            .WithName("ProcessCourierExpirations");

        admin.MapGet("/withdrawals", async (int? limit, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListAdminCourierWithdrawalsQuery(limit ?? 100), ct)).ToHttp())
            .RequirePermission(CouriersPermissions.Manage)
            .Produces<IReadOnlyList<CourierPayoutDto>>()
            .WithName("ListAdminCourierWithdrawals");

        admin.MapPost("/{profileId:guid}/adjustments", async (Guid profileId, CourierAdjustmentBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new CreateCourierManualAdjustmentCommand(profileId, body.SignedAmountCents, body.Reason), ct)).ToHttp())
            .RequirePermission(CouriersPermissions.Manage)
            .Produces<CourierLedgerEntryDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("CreateCourierManualAdjustment");
    }

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        await services.GetRequiredService<CouriersDbContext>().Database.MigrateAsync(cancellationToken);
}

public sealed record CourierAvailabilityBody(bool IsOnline, double? Latitude = null, double? Longitude = null);

public sealed record CourierReasonBody(string Reason);

public sealed record CourierWithdrawalBody(long AmountCents, string? PixKey = null, string? IdempotencyKey = null);

public sealed record CourierAdjustmentBody(long SignedAmountCents, string Reason);

/// <summary>Gateway Pix simulado para entregadores até o fechamento do ADR-005 (SPEC-LOG-003).</summary>
public sealed class SimulatedCourierPayoutGateway : ICourierPayoutGateway
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _nextFailures = new();

    public void EnqueueSimulatedFailure(string reason) => _nextFailures.Enqueue(reason);

    public Task<CourierPayoutGatewayResult> SendPixAsync(Guid payoutId, string pixKeyCpf, long amountCents, string idempotencyKey, CancellationToken cancellationToken)
    {
        if (_nextFailures.TryDequeue(out var failureReason))
        {
            return Task.FromResult(new CourierPayoutGatewayResult(false, null, failureReason));
        }

        return Task.FromResult(new CourierPayoutGatewayResult(true, $"PIX-SIM-{payoutId:N}"[..24], null));
    }
}

internal sealed class CourierWalletStore(CouriersDbContext db) : ICourierWalletStore
{
    public Task<bool> HasLedgerReferenceAsync(string referenceKey, CancellationToken cancellationToken) =>
        db.LedgerEntries.AnyAsync(e => e.ReferenceKey == referenceKey, cancellationToken);

    public async Task<long> GetAvailableBalanceCentsAsync(Guid courierProfileId, CancellationToken cancellationToken) =>
        await db.LedgerEntries
            .Where(e => e.CourierProfileId == courierProfileId)
            .SumAsync(e => (long?)e.AmountCents, cancellationToken) ?? 0L;

    public async Task<long> GetPendingPayoutsCentsAsync(Guid courierProfileId, CancellationToken cancellationToken) =>
        await db.Payouts
            .Where(p => p.CourierProfileId == courierProfileId && p.Status == CourierPayoutStatus.Pending)
            .SumAsync(p => (long?)p.AmountCents, cancellationToken) ?? 0L;

    public async Task<long> GetEarningsSinceCentsAsync(Guid courierProfileId, DateTimeOffset since, CancellationToken cancellationToken) =>
        await db.LedgerEntries
            .Where(e => e.CourierProfileId == courierProfileId && e.Kind == CourierLedgerEntryKind.DeliveryCredit && e.CreatedAt >= since)
            .SumAsync(e => (long?)e.AmountCents, cancellationToken) ?? 0L;

    public async Task<IReadOnlyList<CourierLedgerEntry>> ListLedgerAsync(Guid courierProfileId, int limit, CancellationToken cancellationToken) =>
        await db.LedgerEntries.AsNoTracking()
            .Where(e => e.CourierProfileId == courierProfileId)
            .OrderByDescending(e => e.CreatedAt)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public Task<CourierPayout?> GetPayoutByIdempotencyAsync(Guid courierProfileId, string idempotencyKey, CancellationToken cancellationToken) =>
        db.Payouts.SingleOrDefaultAsync(p => p.CourierProfileId == courierProfileId && p.IdempotencyKey == idempotencyKey, cancellationToken);

    public async Task<IReadOnlyList<CourierPayout>> ListPayoutsAsync(Guid? courierProfileId, int limit, CancellationToken cancellationToken)
    {
        var q = db.Payouts.AsNoTracking().AsQueryable();
        if (courierProfileId.HasValue)
        {
            q = q.Where(p => p.CourierProfileId == courierProfileId.Value);
        }

        return await q.OrderByDescending(p => p.CreatedAt).Take(limit).ToListAsync(cancellationToken);
    }

    public void AddLedgerEntry(CourierLedgerEntry entry) => db.LedgerEntries.Add(entry);

    public void AddPayout(CourierPayout payout) => db.Payouts.Add(payout);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

internal sealed class CouriersStore(CouriersDbContext db) : ICouriersStore
{
    public Task<CourierProfile?> GetByAccountAsync(Guid accountId, CancellationToken cancellationToken) =>
        db.Profiles.Include(p => p.Documents).SingleOrDefaultAsync(p => p.AccountId == accountId, cancellationToken);

    public Task<CourierProfile?> GetByIdAsync(Guid profileId, CancellationToken cancellationToken) =>
        db.Profiles.Include(p => p.Documents).SingleOrDefaultAsync(p => p.Id == profileId, cancellationToken);

    public Task<bool> CpfExistsForOtherAsync(string cpf, Guid excludeAccountId, CancellationToken cancellationToken) =>
        db.Profiles.AnyAsync(p => p.Cpf == cpf && p.AccountId != excludeAccountId, cancellationToken);

    public async Task<IReadOnlyList<CourierProfile>> ListAsync(CourierStatus? status, string? city, CancellationToken cancellationToken)
    {
        var q = db.Profiles.AsNoTracking().Include(p => p.Documents).AsQueryable();
        if (status.HasValue)
        {
            q = q.Where(p => p.Status == status.Value);
        }

        if (!string.IsNullOrWhiteSpace(city))
        {
            var c = city.Trim();
            q = q.Where(p => p.City == c);
        }

        return await q.OrderByDescending(p => p.UpdatedAt).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<CourierProfile>> ListApprovedOnlineAsync(
        string city,
        string state,
        IReadOnlyCollection<CourierVehicleType>? vehicles,
        CancellationToken cancellationToken)
    {
        var q = db.Profiles.AsNoTracking()
            .Where(p => p.Status == CourierStatus.Approved
                && p.IsOnline
                && p.City == city
                && p.State == state);

        if (vehicles is { Count: > 0 })
        {
            q = q.Where(p => vehicles.Contains(p.VehicleType));
        }

        return await q.ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<CourierProfile>> ListApprovedWithDocumentsAsync(CancellationToken cancellationToken) =>
        await db.Profiles.Include(p => p.Documents)
            .Where(p => p.Status == CourierStatus.Approved)
            .ToListAsync(cancellationToken);

    public Task<CourierAvailabilitySession?> GetOpenSessionAsync(Guid profileId, CancellationToken cancellationToken) =>
        db.Sessions.Where(s => s.CourierProfileId == profileId && s.EndedAt == null)
            .OrderByDescending(s => s.StartedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<CourierAvailabilitySession>> ListSessionsSinceAsync(Guid profileId, DateTimeOffset since, CancellationToken cancellationToken) =>
        await db.Sessions.AsNoTracking()
            .Where(s => s.CourierProfileId == profileId && s.StartedAt >= since)
            .ToListAsync(cancellationToken);

    public void AddProfile(CourierProfile profile) => db.Profiles.Add(profile);

    public void AddSession(CourierAvailabilitySession session) => db.Sessions.Add(session);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

internal sealed class CourierDirectory(ICouriersStore store, IClock clock) : ICourierDirectory
{
    public async Task<IReadOnlyList<EligibleCourierSnapshot>> ListEligibleOnlineAsync(
        string city,
        string state,
        IReadOnlyCollection<string>? vehicleTypes,
        CancellationToken cancellationToken)
    {
        IReadOnlyCollection<CourierVehicleType>? parsed = null;
        if (vehicleTypes is { Count: > 0 })
        {
            var list = vehicleTypes.Select(CourierMap.ParseVehicle).Where(v => v.HasValue).Select(v => v!.Value).ToList();
            if (list.Count > 0)
            {
                parsed = list;
            }
        }

        var couriers = await store.ListApprovedOnlineAsync(city.Trim(), state.Trim().ToUpperInvariant(), parsed, cancellationToken);
        return couriers.Select(p => new EligibleCourierSnapshot(
            p.Id,
            p.AccountId,
            p.FullName,
            CourierMap.VehicleName(p.VehicleType),
            p.City,
            p.State,
            p.LastLatitude,
            p.LastLongitude,
            p.RatingAverage,
            p.AcceptanceRate(),
            p.CompletedDeliveriesCount)).ToList();
    }

    public async Task<CourierProfileRef?> GetByAccountAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var p = await store.GetByAccountAsync(accountId, cancellationToken);
        return p is null
            ? null
            : new CourierProfileRef(p.Id, p.AccountId, p.FullName, p.Cpf, CourierMap.VehicleName(p.VehicleType), CourierMap.StatusName(p.Status), p.IsOnline);
    }

    public async Task RecordOfferOutcomeAsync(Guid accountId, bool accepted, CancellationToken cancellationToken)
    {
        var p = await store.GetByAccountAsync(accountId, cancellationToken);
        if (p is null)
        {
            return;
        }

        p.RecordOfferOutcome(accepted, clock.UtcNow);
        await store.SaveChangesAsync(cancellationToken);
    }

    public async Task RecordDeliveryCompletedAsync(Guid accountId, int durationSeconds, CancellationToken cancellationToken)
    {
        var p = await store.GetByAccountAsync(accountId, cancellationToken);
        if (p is null)
        {
            return;
        }

        p.RecordDeliveryCompleted(durationSeconds, clock.UtcNow);
        await store.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateLocationAsync(Guid accountId, double latitude, double longitude, CancellationToken cancellationToken)
    {
        var p = await store.GetByAccountAsync(accountId, cancellationToken);
        if (p is null)
        {
            return;
        }

        p.UpdateLocation(latitude, longitude, clock.UtcNow);
        await store.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>Rotina diária de validade de documentos de entregadores (RN-LOG-07).</summary>
internal sealed class CourierDocumentExpirationJob(IServiceScopeFactory scopes, ILogger<CourierDocumentExpirationJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(6));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new ProcessCourierExpirationsCommand(), stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Falha na rotina de validade de documentos de entregadores");
            }
        }
    }
}
