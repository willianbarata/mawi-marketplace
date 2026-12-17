using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Couriers.Domain;

public enum CourierLedgerEntryKind
{
    DeliveryCredit = 0,
    WithdrawalDebit = 1,
    WithdrawalReversal = 2,
    ManualAdjustment = 3,
}

public enum CourierPayoutStatus
{
    Pending = 0,
    Completed = 1,
    Failed = 2,
}

public static class CourierWalletErrors
{
    public static readonly Error BelowMinimumWithdrawal = Error.Validation("couriers.below_minimum_withdrawal", "Valor abaixo do saque mínimo permitido.");
    public static readonly Error InsufficientBalance = Error.Conflict("couriers.insufficient_balance", "Saldo disponível insuficiente para este saque.");
    public static readonly Error WithdrawalPixMustMatchCpf = Error.Failure("couriers.pix_must_match_cpf", "O saque via Pix só é permitido para a chave CPF do próprio entregador (RN-LOG-06).");
    public static readonly Error InvalidAdjustment = Error.Validation("couriers.invalid_adjustment", "Informe um valor diferente de zero e o motivo do ajuste.");
    public static readonly Error IdempotencyKeyRequired = Error.Validation("couriers.idempotency_key_required", "Informe a chave de idempotência para solicitar o saque.");
}

/// <summary>Lançamento imutável (append-only) do livro-razão da carteira do entregador (SPEC-LOG-003 RN-LOG3-01).</summary>
public sealed class CourierLedgerEntry : Entity<Guid>
{
    private CourierLedgerEntry()
    {
    }

    public Guid CourierProfileId { get; private set; }

    public Guid AccountId { get; private set; }

    public CourierLedgerEntryKind Kind { get; private set; }

    /// <summary>Valor com sinal em centavos (+ crédito/estorno, - saque/débito).</summary>
    public long AmountCents { get; private set; }

    /// <summary>Chave única de idempotência (ex.: delivery:{id}, payout:{id}, payout_reversal:{id}).</summary>
    public string ReferenceKey { get; private set; } = string.Empty;

    public string Description { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public static CourierLedgerEntry DeliveryCredit(Guid profileId, Guid accountId, Guid deliveryId, long payoutCents, DateTimeOffset now) => new()
    {
        Id = Ids.New(),
        CourierProfileId = profileId,
        AccountId = accountId,
        Kind = CourierLedgerEntryKind.DeliveryCredit,
        AmountCents = Math.Abs(payoutCents),
        ReferenceKey = $"delivery:{deliveryId:D}",
        Description = "Repasse de entrega na Rede MAWI",
        CreatedAt = now,
    };

    public static CourierLedgerEntry WithdrawalDebit(Guid profileId, Guid accountId, Guid payoutId, long amountCents, DateTimeOffset now) => new()
    {
        Id = Ids.New(),
        CourierProfileId = profileId,
        AccountId = accountId,
        Kind = CourierLedgerEntryKind.WithdrawalDebit,
        AmountCents = -Math.Abs(amountCents),
        ReferenceKey = $"payout:{payoutId:D}",
        Description = "Saque via Pix para o próprio CPF",
        CreatedAt = now,
    };

    public static CourierLedgerEntry WithdrawalReversal(Guid profileId, Guid accountId, Guid payoutId, long amountCents, string reason, DateTimeOffset now) => new()
    {
        Id = Ids.New(),
        CourierProfileId = profileId,
        AccountId = accountId,
        Kind = CourierLedgerEntryKind.WithdrawalReversal,
        AmountCents = Math.Abs(amountCents),
        ReferenceKey = $"payout_reversal:{payoutId:D}",
        Description = $"Estorno automático de saque: {Truncate(reason, 200)}",
        CreatedAt = now,
    };

    public static CourierLedgerEntry ManualAdjustment(Guid profileId, Guid accountId, long signedAmountCents, string reason, DateTimeOffset now)
    {
        var id = Ids.New();
        return new CourierLedgerEntry
        {
            Id = id,
            CourierProfileId = profileId,
            AccountId = accountId,
            Kind = CourierLedgerEntryKind.ManualAdjustment,
            AmountCents = signedAmountCents,
            ReferenceKey = $"adjustment:{id:D}",
            Description = Truncate(reason.Trim(), 240),
            CreatedAt = now,
        };
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}

/// <summary>Solicitação de saque via Pix exclusivo para o CPF do próprio entregador (SPEC-LOG-003 RN-LOG-06).</summary>
public sealed class CourierPayout : Entity<Guid>
{
    private CourierPayout()
    {
    }

    public Guid CourierProfileId { get; private set; }

    public Guid AccountId { get; private set; }

    public long AmountCents { get; private set; }

    public string PixKey { get; private set; } = string.Empty;

    public string IdempotencyKey { get; private set; } = string.Empty;

    public CourierPayoutStatus Status { get; private set; }

    public string? ExternalRef { get; private set; }

    public string? FailureReason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public static Result<CourierPayout> Create(
        CourierProfile profile,
        long amountCents,
        string? pixKey,
        string? idempotencyKey,
        long minWithdrawalCents,
        long availableBalanceCents,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return CourierWalletErrors.IdempotencyKeyRequired;
        }

        if (amountCents < minWithdrawalCents)
        {
            return CourierWalletErrors.BelowMinimumWithdrawal;
        }

        var targetPix = string.IsNullOrWhiteSpace(pixKey) ? profile.Cpf : CpfValidator.DigitsOnly(pixKey);
        if (!string.Equals(targetPix, profile.Cpf, StringComparison.Ordinal))
        {
            return CourierWalletErrors.WithdrawalPixMustMatchCpf;
        }

        if (availableBalanceCents < amountCents)
        {
            return CourierWalletErrors.InsufficientBalance;
        }

        return new CourierPayout
        {
            Id = Ids.New(),
            CourierProfileId = profile.Id,
            AccountId = profile.AccountId,
            AmountCents = amountCents,
            PixKey = profile.Cpf,
            IdempotencyKey = idempotencyKey.Trim(),
            Status = CourierPayoutStatus.Pending,
            CreatedAt = now,
        };
    }

    public void MarkCompleted(string externalRef, DateTimeOffset now)
    {
        Status = CourierPayoutStatus.Completed;
        ExternalRef = externalRef.Length > 120 ? externalRef[..120] : externalRef;
        FailureReason = null;
        CompletedAt = now;
    }

    public void MarkFailed(string reason, DateTimeOffset now)
    {
        Status = CourierPayoutStatus.Failed;
        FailureReason = reason.Length > 300 ? reason[..300] : reason;
        CompletedAt = now;
    }
}

/// <summary>Cálculos puros da carteira e transparência de ganho por hora (docs/03 §6, SPEC-LOG-003).</summary>
public static class CourierWalletCalculator
{
    public static long AvailableBalance(IEnumerable<CourierLedgerEntry> entries) =>
        entries.Sum(e => e.AmountCents);

    public static long AverageEarningsPerHourCents(long earnings30dCents, double onlineHours30d)
    {
        if (earnings30dCents <= 0 || onlineHours30d <= 0.01)
        {
            return 0;
        }

        return (long)Math.Round(earnings30dCents / onlineHours30d, MidpointRounding.AwayFromZero);
    }
}
