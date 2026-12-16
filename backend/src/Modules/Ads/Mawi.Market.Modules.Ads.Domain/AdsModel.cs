using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Ads.Domain;

public static class AdPackageCodes
{
    public const string Bump = "bump";
    public const string CategoryHighlight = "category_highlight";
    public const string HomeShowcase = "home_showcase";
    public const string ProMonthly = "pro_monthly";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Bump, CategoryHighlight, HomeShowcase, ProMonthly,
    };

    public static bool RequiresListing(string code) =>
        !string.Equals(code, ProMonthly, StringComparison.OrdinalIgnoreCase);

    public static int BoostRankFor(string code) => code.ToLowerInvariant() switch
    {
        HomeShowcase => 200,
        CategoryHighlight => 100,
        _ => 0,
    };
}

public enum AdOrderStatus
{
    PendingPayment = 0,
    Active = 1,
    Expired = 2,
    CancelledByModeration = 3,
    RefundedSystemError = 4,
}

public static class AdsErrors
{
    public static readonly Error InvalidPackage = Error.Validation("ads.invalid_package", "Pacote de destaque ou plano inválido.");
    public static readonly Error ListingRequired = Error.Validation("ads.listing_required", "Informe o anúncio para contratar este destaque.");
    public static readonly Error ListingNotFound = Error.NotFound("ads.listing_not_found", "Anúncio não encontrado.");
    public static readonly Error ListingNotEligible = Error.Conflict("ads.listing_not_eligible", "Este anúncio não está elegível para destaque no estado atual.");
    public static readonly Error OrderNotFound = Error.NotFound("ads.order_not_found", "Pedido de destaque não encontrado.");
    public static readonly Error InvalidTransition = Error.Conflict("ads.invalid_transition", "Esta operação não é permitida no estado atual do pedido.");
    public static readonly Error ReasonRequired = Error.Validation("ads.reason_required", "Informe o motivo do estorno.");
    public static readonly Error ProRequired = Error.Forbidden("ads.pro_required", "O painel de estatísticas e leads é exclusivo para assinantes do Plano Profissional.");
}

/// <summary>Pedido de destaque (R6) ou assinatura do Plano Profissional (R7) — SPEC-ADS-001.</summary>
public sealed class AdOrder : Entity<Guid>
{
    private AdOrder()
    {
    }

    public Guid AccountId { get; private set; }

    public Guid? ListingId { get; private set; }

    public string PackageCode { get; private set; } = string.Empty;

    public long PriceCents { get; private set; }

    public int DurationDays { get; private set; }

    public AdOrderStatus Status { get; private set; }

    public string PaymentRef { get; private set; } = string.Empty;

    public string PixCode { get; private set; } = string.Empty;

    public DateTimeOffset? StartsAt { get; private set; }

    public DateTimeOffset? EndsAt { get; private set; }

    public string? CancelledReason { get; private set; }

    public DateTimeOffset? RefundedAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<AdOrder> Create(
        Guid accountId,
        Guid? listingId,
        string packageCode,
        long priceCents,
        int durationDays,
        DateTimeOffset now)
    {
        var normalized = packageCode?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!AdPackageCodes.All.Contains(normalized) || priceCents <= 0)
        {
            return AdsErrors.InvalidPackage;
        }

        if (AdPackageCodes.RequiresListing(normalized) && !listingId.HasValue)
        {
            return AdsErrors.ListingRequired;
        }

        var id = Ids.New();
        var paymentRef = $"ADS-{id.ToString("N")[..12].ToUpperInvariant()}";
        var pixCode = $"00020126580014BR.GOV.BCB.PIX0136mawi-ads-{id:N}5204000053039865802BR5910MAWI ADS6014CIDADE EXEMPLO62070503***6304ABCD";

        return new AdOrder
        {
            Id = id,
            AccountId = accountId,
            ListingId = AdPackageCodes.RequiresListing(normalized) ? listingId : null,
            PackageCode = normalized,
            PriceCents = priceCents,
            DurationDays = Math.Max(0, durationDays),
            Status = AdOrderStatus.PendingPayment,
            PaymentRef = paymentRef,
            PixCode = pixCode,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    public Result Activate(DateTimeOffset now)
    {
        if (Status != AdOrderStatus.PendingPayment)
        {
            return AdsErrors.InvalidTransition;
        }

        Status = AdOrderStatus.Active;
        StartsAt = now;
        EndsAt = DurationDays > 0 ? now.AddDays(DurationDays) : now;
        UpdatedAt = now;
        return Result.Success();
    }

    /// <summary>RN-CLS-13: anúncio recusado/removido por moderação perde o destaque sem reembolso.</summary>
    public Result CancelByModeration(string reason, DateTimeOffset now)
    {
        if (Status != AdOrderStatus.Active)
        {
            return AdsErrors.InvalidTransition;
        }

        Status = AdOrderStatus.CancelledByModeration;
        CancelledReason = string.IsNullOrWhiteSpace(reason) ? "Anúncio despublicado pela moderação." : reason.Trim();
        EndsAt = now;
        UpdatedAt = now;
        return Result.Success();
    }

    /// <summary>RN-CLS-13: estorno total por erro do sistema ou da plataforma.</summary>
    public Result RefundSystemError(string reason, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 5)
        {
            return AdsErrors.ReasonRequired;
        }

        if (Status is not (AdOrderStatus.Active or AdOrderStatus.Expired or AdOrderStatus.PendingPayment))
        {
            return AdsErrors.InvalidTransition;
        }

        Status = AdOrderStatus.RefundedSystemError;
        CancelledReason = reason.Trim();
        RefundedAt = now;
        EndsAt = now;
        UpdatedAt = now;
        return Result.Success();
    }

    public bool IsActiveAt(DateTimeOffset now) =>
        Status == AdOrderStatus.Active && (!EndsAt.HasValue || EndsAt.Value > now);
}

/// <summary>Assinatura do Plano Profissional no Desapega (R7, RN-TNS-07).</summary>
public sealed class ProfessionalSubscription : Entity<Guid>
{
    private ProfessionalSubscription()
    {
    }

    public Guid AccountId { get; private set; }

    public Guid LastOrderId { get; private set; }

    public int MaxPerCategory { get; private set; }

    public int MaxTotal { get; private set; }

    public DateTimeOffset StartsAt { get; private set; }

    public DateTimeOffset EndsAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static ProfessionalSubscription Create(Guid accountId, Guid orderId, int durationDays, int maxPerCategory, int maxTotal, DateTimeOffset now) => new()
    {
        Id = Ids.New(),
        AccountId = accountId,
        LastOrderId = orderId,
        MaxPerCategory = maxPerCategory,
        MaxTotal = maxTotal,
        StartsAt = now,
        EndsAt = now.AddDays(durationDays),
        UpdatedAt = now,
    };

    public void Extend(Guid orderId, int durationDays, int maxPerCategory, int maxTotal, DateTimeOffset now)
    {
        var anchor = EndsAt > now ? EndsAt : now;
        LastOrderId = orderId;
        MaxPerCategory = maxPerCategory;
        MaxTotal = maxTotal;
        EndsAt = anchor.AddDays(durationDays);
        UpdatedAt = now;
    }

    public bool IsActiveAt(DateTimeOffset now) => EndsAt > now;
}

/// <summary>Contadores de visualizações e leads por anúncio (painel do Plano Profissional — R7).</summary>
public sealed class ListingMetric : Entity<Guid>
{
    private ListingMetric()
    {
    }

    public Guid ListingId { get; private set; }

    public Guid OwnerAccountId { get; private set; }

    public int ViewsCount { get; private set; }

    public int LeadsCount { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static ListingMetric Create(Guid listingId, Guid ownerAccountId, DateTimeOffset now) => new()
    {
        Id = Ids.New(),
        ListingId = listingId,
        OwnerAccountId = ownerAccountId,
        ViewsCount = 0,
        LeadsCount = 0,
        UpdatedAt = now,
    };

    public void IncrementViews(DateTimeOffset now)
    {
        ViewsCount++;
        UpdatedAt = now;
    }

    public void IncrementLeads(DateTimeOffset now)
    {
        LeadsCount++;
        UpdatedAt = now;
    }
}
