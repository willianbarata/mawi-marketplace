using System.Collections.Concurrent;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Couriers.Domain;
using Mawi.Market.Modules.Delivery.Contracts;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Modules.Couriers.Application;

public sealed class CourierWalletOptions
{
    public const string Section = "CourierWallet";

    /// <summary>Valor mínimo de saque via Pix em centavos (padrão R$ 10,00).</summary>
    public long MinWithdrawalCents { get; set; } = 1000;
}

public sealed record CourierPayoutGatewayResult(bool Succeeded, string? ExternalRef, string? FailureReason);

/// <summary>Porta de repasse Pix para o entregador (simulada até ADR-005 — SPEC-LOG-003).</summary>
public interface ICourierPayoutGateway
{
    Task<CourierPayoutGatewayResult> SendPixAsync(Guid payoutId, string pixKeyCpf, long amountCents, string idempotencyKey, CancellationToken cancellationToken);
}

public interface ICourierWalletStore
{
    Task<bool> HasLedgerReferenceAsync(string referenceKey, CancellationToken cancellationToken);

    Task<long> GetAvailableBalanceCentsAsync(Guid courierProfileId, CancellationToken cancellationToken);

    Task<long> GetPendingPayoutsCentsAsync(Guid courierProfileId, CancellationToken cancellationToken);

    Task<long> GetEarningsSinceCentsAsync(Guid courierProfileId, DateTimeOffset since, CancellationToken cancellationToken);

    Task<IReadOnlyList<CourierLedgerEntry>> ListLedgerAsync(Guid courierProfileId, int limit, CancellationToken cancellationToken);

    Task<CourierPayout?> GetPayoutByIdempotencyAsync(Guid courierProfileId, string idempotencyKey, CancellationToken cancellationToken);

    Task<IReadOnlyList<CourierPayout>> ListPayoutsAsync(Guid? courierProfileId, int limit, CancellationToken cancellationToken);

    void AddLedgerEntry(CourierLedgerEntry entry);

    void AddPayout(CourierPayout payout);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

// ---------- DTOs ----------

public sealed record CourierLedgerEntryDto(
    Guid Id,
    string Kind,
    long AmountCents,
    string ReferenceKey,
    string Description,
    DateTimeOffset CreatedAt);

public sealed record CourierPayoutDto(
    Guid Id,
    Guid CourierProfileId,
    long AmountCents,
    string PixKeyMasked,
    string Status,
    string? ExternalRef,
    string? FailureReason,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt);

public sealed record CourierWalletDto(
    long AvailableCents,
    long PendingCents,
    long TotalEarned30dCents,
    double OnlineHours30d,
    long AverageEarningsPerHourCents,
    long MinWithdrawalCents,
    string PixKeyMasked,
    IReadOnlyList<CourierLedgerEntryDto> Entries);

internal static class CourierWalletMap
{
    public static string EntryKind(CourierLedgerEntryKind k) => k switch
    {
        CourierLedgerEntryKind.DeliveryCredit => "delivery_credit",
        CourierLedgerEntryKind.WithdrawalDebit => "withdrawal_debit",
        CourierLedgerEntryKind.WithdrawalReversal => "withdrawal_reversal",
        CourierLedgerEntryKind.ManualAdjustment => "manual_adjustment",
        _ => "delivery_credit",
    };

    public static string PayoutStatus(CourierPayoutStatus s) => s switch
    {
        CourierPayoutStatus.Pending => "pending",
        CourierPayoutStatus.Completed => "completed",
        CourierPayoutStatus.Failed => "failed",
        _ => "pending",
    };

    public static CourierLedgerEntryDto Entry(CourierLedgerEntry e) => new(
        e.Id,
        EntryKind(e.Kind),
        e.AmountCents,
        e.ReferenceKey,
        e.Description,
        e.CreatedAt);

    public static CourierPayoutDto Payout(CourierPayout p) => new(
        p.Id,
        p.CourierProfileId,
        p.AmountCents,
        CourierMap.MaskCpf(p.PixKey),
        PayoutStatus(p.Status),
        p.ExternalRef,
        p.FailureReason,
        p.CreatedAt,
        p.CompletedAt);
}

/// <summary>Consome NetworkDeliveryCompletedIntegrationEvent e credita o ganho na carteira de forma idempotente (CA-LOG3-01).</summary>
internal sealed class NetworkDeliveryCompletedHandler(
    ICouriersStore couriersStore,
    ICourierWalletStore walletStore) : IIntegrationEventHandler<NetworkDeliveryCompletedIntegrationEvent>
{
    public async Task Handle(NetworkDeliveryCompletedIntegrationEvent message, CancellationToken cancellationToken)
    {
        if (message.CourierPayoutCents <= 0)
        {
            return;
        }

        var referenceKey = $"delivery:{message.DeliveryId:D}";
        if (await walletStore.HasLedgerReferenceAsync(referenceKey, cancellationToken))
        {
            return;
        }

        var profile = await couriersStore.GetByAccountAsync(message.CourierAccountId, cancellationToken);
        if (profile is null)
        {
            return;
        }

        var entry = CourierLedgerEntry.DeliveryCredit(
            profile.Id,
            profile.AccountId,
            message.DeliveryId,
            message.CourierPayoutCents,
            message.CompletedAt);

        walletStore.AddLedgerEntry(entry);
        await walletStore.SaveChangesAsync(cancellationToken);
    }
}

// ---------- Consultas e comandos do entregador ----------

public sealed record GetMyCourierWalletQuery(int Limit = 50) : IQuery<CourierWalletDto>;

internal sealed class GetMyCourierWalletHandler(
    ICouriersStore couriersStore,
    ICourierWalletStore walletStore,
    CourierWalletOptions options,
    ICurrentUser user,
    IClock clock) : IQueryHandler<GetMyCourierWalletQuery, CourierWalletDto>
{
    public async Task<Result<CourierWalletDto>> Handle(GetMyCourierWalletQuery request, CancellationToken cancellationToken)
    {
        var profile = await couriersStore.GetByAccountAsync(user.UserId!.Value, cancellationToken);
        if (profile is null)
        {
            return CouriersErrors.ProfileNotFound;
        }

        var now = clock.UtcNow;
        var since30d = now.AddDays(-30);
        var available = await walletStore.GetAvailableBalanceCentsAsync(profile.Id, cancellationToken);
        var pending = await walletStore.GetPendingPayoutsCentsAsync(profile.Id, cancellationToken);
        var earned30d = await walletStore.GetEarningsSinceCentsAsync(profile.Id, since30d, cancellationToken);
        var entries = await walletStore.ListLedgerAsync(profile.Id, Math.Clamp(request.Limit, 1, 100), cancellationToken);
        var sessions = await couriersStore.ListSessionsSinceAsync(profile.Id, since30d, cancellationToken);
        var onlineHours30d = Math.Round(sessions.Sum(s => s.DurationSeconds(now)) / 3600.0, 2);
        var avgPerHour = CourierWalletCalculator.AverageEarningsPerHourCents(earned30d, onlineHours30d);

        return new CourierWalletDto(
            available,
            pending,
            earned30d,
            onlineHours30d,
            avgPerHour,
            options.MinWithdrawalCents,
            CourierMap.MaskCpf(profile.PixKey),
            entries.Select(CourierWalletMap.Entry).ToList());
    }
}

public sealed record ListMyCourierWithdrawalsQuery(int Limit = 50) : IQuery<IReadOnlyList<CourierPayoutDto>>;

internal sealed class ListMyCourierWithdrawalsHandler(
    ICouriersStore couriersStore,
    ICourierWalletStore walletStore,
    ICurrentUser user) : IQueryHandler<ListMyCourierWithdrawalsQuery, IReadOnlyList<CourierPayoutDto>>
{
    public async Task<Result<IReadOnlyList<CourierPayoutDto>>> Handle(ListMyCourierWithdrawalsQuery request, CancellationToken cancellationToken)
    {
        var profile = await couriersStore.GetByAccountAsync(user.UserId!.Value, cancellationToken);
        if (profile is null)
        {
            return CouriersErrors.ProfileNotFound;
        }

        var list = await walletStore.ListPayoutsAsync(profile.Id, Math.Clamp(request.Limit, 1, 100), cancellationToken);
        return list.Select(CourierWalletMap.Payout).ToList();
    }
}

public sealed record RequestCourierWithdrawalCommand(long AmountCents, string? PixKey, string IdempotencyKey) : ICommand<CourierPayoutDto>;

internal sealed class RequestCourierWithdrawalHandler(
    ICouriersStore couriersStore,
    ICourierWalletStore walletStore,
    ICourierPayoutGateway gateway,
    CourierWalletOptions options,
    ICurrentUser user,
    IClock clock) : ICommandHandler<RequestCourierWithdrawalCommand, CourierPayoutDto>
{
    // Lock por entregador para evitar condição de corrida / saldo negativo em saques concorrentes (RN-LOG-06)
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> CourierLocks = new();

    public async Task<Result<CourierPayoutDto>> Handle(RequestCourierWithdrawalCommand request, CancellationToken cancellationToken)
    {
        var profile = await couriersStore.GetByAccountAsync(user.UserId!.Value, cancellationToken);
        if (profile is null)
        {
            return CouriersErrors.ProfileNotFound;
        }

        var sem = CourierLocks.GetOrAdd(profile.Id, _ => new SemaphoreSlim(1, 1));
        await sem.WaitAsync(cancellationToken);
        try
        {
            if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
            {
                var existing = await walletStore.GetPayoutByIdempotencyAsync(profile.Id, request.IdempotencyKey.Trim(), cancellationToken);
                if (existing is not null)
                {
                    return CourierWalletMap.Payout(existing);
                }
            }

            var now = clock.UtcNow;
            var available = await walletStore.GetAvailableBalanceCentsAsync(profile.Id, cancellationToken);
            var created = CourierPayout.Create(
                profile,
                request.AmountCents,
                request.PixKey,
                request.IdempotencyKey,
                options.MinWithdrawalCents,
                available,
                now);
            if (created.IsFailure)
            {
                return created.Error;
            }

            var payout = created.Value;
            var debit = CourierLedgerEntry.WithdrawalDebit(profile.Id, profile.AccountId, payout.Id, payout.AmountCents, now);
            walletStore.AddPayout(payout);
            walletStore.AddLedgerEntry(debit);
            await walletStore.SaveChangesAsync(cancellationToken);

            // Envia Pix no gateway; em falha técnica, estorna automaticamente via WithdrawalReversal (CA-LOG3-03)
            var transfer = await gateway.SendPixAsync(payout.Id, payout.PixKey, payout.AmountCents, payout.IdempotencyKey, cancellationToken);
            var doneAt = clock.UtcNow;
            if (transfer.Succeeded)
            {
                payout.MarkCompleted(transfer.ExternalRef ?? $"SIM-{payout.Id:N}", doneAt);
            }
            else
            {
                var reason = string.IsNullOrWhiteSpace(transfer.FailureReason) ? "Falha no provedor Pix." : transfer.FailureReason;
                payout.MarkFailed(reason, doneAt);
                walletStore.AddLedgerEntry(CourierLedgerEntry.WithdrawalReversal(profile.Id, profile.AccountId, payout.Id, payout.AmountCents, reason, doneAt));
            }

            await walletStore.SaveChangesAsync(cancellationToken);
            return CourierWalletMap.Payout(payout);
        }
        finally
        {
            sem.Release();
        }
    }
}

// ---------- Backoffice ----------

public sealed record ListAdminCourierWithdrawalsQuery(int Limit = 100) : IQuery<IReadOnlyList<CourierPayoutDto>>;

internal sealed class ListAdminCourierWithdrawalsHandler(ICourierWalletStore walletStore)
    : IQueryHandler<ListAdminCourierWithdrawalsQuery, IReadOnlyList<CourierPayoutDto>>
{
    public async Task<Result<IReadOnlyList<CourierPayoutDto>>> Handle(ListAdminCourierWithdrawalsQuery request, CancellationToken cancellationToken)
    {
        var list = await walletStore.ListPayoutsAsync(null, Math.Clamp(request.Limit, 1, 200), cancellationToken);
        return list.Select(CourierWalletMap.Payout).ToList();
    }
}

public sealed record CreateCourierManualAdjustmentCommand(Guid CourierProfileId, long SignedAmountCents, string Reason) : ICommand<CourierLedgerEntryDto>;

internal sealed class CreateCourierManualAdjustmentHandler(
    ICouriersStore couriersStore,
    ICourierWalletStore walletStore,
    IAuditTrail audit,
    ICurrentUser user,
    IClock clock) : ICommandHandler<CreateCourierManualAdjustmentCommand, CourierLedgerEntryDto>
{
    public async Task<Result<CourierLedgerEntryDto>> Handle(CreateCourierManualAdjustmentCommand request, CancellationToken cancellationToken)
    {
        if (request.SignedAmountCents == 0 || string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length < 5)
        {
            return CourierWalletErrors.InvalidAdjustment;
        }

        var profile = await couriersStore.GetByIdAsync(request.CourierProfileId, cancellationToken);
        if (profile is null)
        {
            return CouriersErrors.ProfileNotFound;
        }

        var entry = CourierLedgerEntry.ManualAdjustment(profile.Id, profile.AccountId, request.SignedAmountCents, request.Reason, clock.UtcNow);
        walletStore.AddLedgerEntry(entry);

        audit.Record(new AuditChange(
            null,
            "courier_wallet",
            profile.Id,
            "courier.wallet.manual_adjustment",
            null,
            new Dictionary<string, string?>
            {
                ["amountCents"] = request.SignedAmountCents.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["reason"] = request.Reason.Trim(),
                ["operatorId"] = user.UserId?.ToString(),
            }));

        await walletStore.SaveChangesAsync(cancellationToken);
        return CourierWalletMap.Entry(entry);
    }
}
