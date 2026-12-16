using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Mawi.Market.Modules.Trust.Contracts;
using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Trust.Domain;

public static class TrustErrors
{
    public static readonly Error TermInvalid = Error.Validation("trust.term_invalid", "Informe um termo entre 2 e 80 caracteres.");
    public static readonly Error TermDuplicate = Error.Conflict("trust.term_duplicate", "Este termo já está cadastrado na lista de proibidos.");
    public static readonly Error TermNotFound = Error.NotFound("trust.term_not_found", "Termo proibido não encontrado.");
    public static readonly Error CaseNotFound = Error.NotFound("trust.case_not_found", "Caso de moderação não encontrado.");
    public static readonly Error CaseAlreadyResolved = Error.Conflict("trust.case_already_resolved", "Este caso já foi decidido.");
    public static readonly Error AppealNotFound = Error.NotFound("trust.appeal_not_found", "Recurso não encontrado.");
    public static readonly Error AppealAlreadyOpen = Error.Conflict("trust.appeal_already_open", "Já existe um recurso aberto para este item.");
    public static readonly Error AppealNotEligible = Error.Conflict("trust.appeal_not_eligible", "Apenas anúncios recusados ou em revisão podem receber recurso.");
    public static readonly Error AppealAlreadyDecided = Error.Conflict("trust.appeal_already_decided", "Este recurso já foi analisado.");
    public static readonly Error JustificationRequired = Error.Validation("trust.justification_required", "Explique o motivo do recurso (entre 10 e 1.000 caracteres).");
    public static readonly Error ReasonRequired = Error.Validation("trust.reason_required", "Informe um motivo válido para esta decisão.");
    public static readonly Error AlreadyReported = Error.Conflict("trust.already_reported", "Você já denunciou este item anteriormente.");
    public static readonly Error ReportTargetInvalid = Error.Validation("trust.report_target_invalid", "Alvo ou motivo da denúncia inválido.");
    public static readonly Error CannotReportOwnListing = Error.Conflict("trust.cannot_report_own", "Você não pode denunciar o próprio anúncio.");
    public static readonly Error ListingNotFound = Error.NotFound("trust.listing_not_found", "Anúncio não encontrado.");
    public static readonly Error SanctionInvalid = Error.Validation("trust.sanction_invalid", "Tipo de sanção inválido.");
    public static readonly Error AccountNotFound = Error.NotFound("trust.account_not_found", "Conta não encontrada.");
    public static readonly Error ActionInvalid = Error.Validation("trust.action_invalid", "Ação de moderação inválida.");
    public static readonly Error TextRequired = Error.Validation("trust.text_required", "Informe o texto a analisar.");
}

public enum ProhibitedSeverity
{
    Block = 0,
    Review = 1,
}

public enum ModerationCaseStatus
{
    Open = 0,
    Resolved = 1,
}

public enum ModerationPriority
{
    Normal = 0,
    High = 1,
}

public enum AppealStatus
{
    Open = 0,
    Approved = 1,
    Rejected = 2,
}

public enum SanctionKind
{
    Warning = 0,
    ListingLimit = 1,
    Suspension = 2,
    Ban = 3,
}

public enum BanIdentifierKind
{
    Phone = 0,
    Cpf = 1,
    Device = 2,
}

/// <summary>Normalização de texto e hash SHA-256 para moderação e anti-evasão (RN-TNS-01/06).</summary>
public static partial class TrustTextNormalizer
{
    public static string Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var decomposed = input.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }

        return MultiSpaceRegex().Replace(sb.ToString(), " ").Trim();
    }

    public static bool ContainsTerm(string normalizedText, string normalizedTerm)
    {
        if (string.IsNullOrEmpty(normalizedText) || string.IsNullOrEmpty(normalizedTerm))
        {
            return false;
        }

        var paddedText = $" {normalizedText} ";
        var paddedTerm = $" {normalizedTerm} ";
        return paddedText.Contains(paddedTerm, StringComparison.Ordinal);
    }

    public static string HashIdentifier(BanIdentifierKind kind, string raw)
    {
        var canonical = kind switch
        {
            BanIdentifierKind.Phone or BanIdentifierKind.Cpf => DigitsOnlyRegex().Replace(raw ?? string.Empty, string.Empty),
            _ => (raw ?? string.Empty).Trim().ToLowerInvariant(),
        };
        var payload = $"{kind.ToString().ToLowerInvariant()}:{canonical}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpaceRegex();

    [GeneratedRegex(@"\D")]
    private static partial Regex DigitsOnlyRegex();
}

/// <summary>Regras puras de detecção de golpe em mensagens sem bloquear envio (RN-TNS-04, CA-TNS-02).</summary>
public static partial class TextSafetyRules
{
    private static readonly string[] OffPlatformPhrases =
    [
        "paga por fora",
        "pagar por fora",
        "pix por fora",
        "fora do app",
        "fora da plataforma",
        "deposita antes",
        "depositar antes",
        "transfere antes",
        "transferencia direta",
        "sinal antecipado",
    ];

    private static readonly string[] ScamPhrases =
    [
        "falso comprovante",
        "comprovante falso",
        "intermediario",
        "meu primo vai buscar",
        "motoboy vai buscar",
        "codigo do whatsapp",
        "codigo sms",
        "passa o codigo",
        "manda o codigo",
    ];

    public static TextSafetyResult Analyze(string text)
    {
        var alerts = new List<TextSafetyAlert>();
        var normalized = TrustTextNormalizer.Normalize(text);
        var raw = text ?? string.Empty;

        if (OffPlatformPhrases.Any(p => normalized.Contains(p, StringComparison.Ordinal)))
        {
            alerts.Add(new TextSafetyAlert(
                "off_platform_payment",
                "high",
                "Atenção: nunca faça pagamentos ou transferências por fora do MAWI antes de conferir o item."));
        }

        if (ScamPhrases.Any(p => normalized.Contains(p, StringComparison.Ordinal)))
        {
            alerts.Add(new TextSafetyAlert(
                "scam_pattern",
                "high",
                "Alerta de golpe conhecido: desconfie de intermediários, pedidos de código SMS/WhatsApp ou retirada por terceiros."));
        }

        if (ExternalLinkRegex().IsMatch(raw))
        {
            alerts.Add(new TextSafetyAlert(
                "external_link",
                "medium",
                "Cuidado ao abrir links externos. O MAWI nunca pede dados bancários ou códigos fora do aplicativo."));
        }

        if (PhoneRegex().IsMatch(raw))
        {
            alerts.Add(new TextSafetyAlert(
                "external_contact",
                "low",
                "Prefira manter a negociação no chat do MAWI para preservar o histórico em caso de disputa."));
        }

        // RN-TNS-04: nunca bloqueia a mensagem, apenas alerta.
        return new TextSafetyResult(Allowed: true, alerts);
    }

    [GeneratedRegex(@"(https?://\S+|www\.\S+|wa\.me/\S+|bit\.ly/\S+|tinyurl\.com/\S+|t\.me/\S+)", RegexOptions.IgnoreCase)]
    private static partial Regex ExternalLinkRegex();

    [GeneratedRegex(@"(?<!\d)(?:\+?55\s?)?(?:\(?\d{2}\)?[\s.-]?)?9?\d{4}[\s.-]?\d{4}(?!\d)")]
    private static partial Regex PhoneRegex();
}

/// <summary>Detecção de preço absurdamente abaixo da mediana da categoria (CA-TNS-01).</summary>
public static class PriceAnomalyRules
{
    private static readonly (string Keyword, long MinExpectedCents)[] HighValueFloors =
    [
        ("iphone 15", 200_000),
        ("iphone 14", 150_000),
        ("iphone 13", 120_000),
        ("iphone 16", 250_000),
        ("macbook", 200_000),
        ("playstation 5", 160_000),
        ("ps5", 160_000),
    ];

    public static long? ComputeMedian(IReadOnlyList<long> prices)
    {
        if (prices.Count == 0)
        {
            return null;
        }

        var sorted = prices.OrderBy(p => p).ToArray();
        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }

    public static (bool IsAnomaly, long? ReferenceCents, string? Summary) Evaluate(
        string title,
        long? priceCents,
        IReadOnlyList<long> categoryPrices,
        double maxRatioBelowMedian = 0.25,
        int minSampleSize = 3)
    {
        if (priceCents is null or <= 0)
        {
            return (false, null, null);
        }

        if (categoryPrices.Count >= minSampleSize)
        {
            var median = ComputeMedian(categoryPrices);
            if (median is > 0 && priceCents.Value <= (long)Math.Floor(median.Value * maxRatioBelowMedian))
            {
                var pctBelow = (int)Math.Round((1.0 - ((double)priceCents.Value / median.Value)) * 100);
                return (true, median, $"Preço {pctBelow}% abaixo da mediana da categoria (R$ {priceCents.Value / 100m:N2} vs mediana R$ {median.Value / 100m:N2}).");
            }
        }

        var normalizedTitle = TrustTextNormalizer.Normalize(title);
        foreach (var (keyword, expectedFloor) in HighValueFloors)
        {
            if (normalizedTitle.Contains(keyword, StringComparison.Ordinal)
                && priceCents.Value <= (long)Math.Floor(expectedFloor * maxRatioBelowMedian))
            {
                return (true, expectedFloor, $"Preço muito abaixo do valor de referência para '{keyword}' (R$ {priceCents.Value / 100m:N2}).");
            }
        }

        return (false, null, null);
    }
}

/// <summary>Termo proibido versionado (RN-TNS-02, docs/03 §5.6).</summary>
public sealed class ProhibitedTerm : AggregateRoot<Guid>
{
    private ProhibitedTerm()
    {
    }

    private ProhibitedTerm(Guid id) : base(id)
    {
    }

    public string Term { get; private set; } = string.Empty;

    public string NormalizedTerm { get; private set; } = string.Empty;

    public string CategoryGroup { get; private set; } = string.Empty;

    public ProhibitedSeverity Severity { get; private set; }

    public string ReasonMessage { get; private set; } = string.Empty;

    public bool Active { get; private set; }

    public int Version { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<ProhibitedTerm> Create(
        string term,
        string categoryGroup,
        ProhibitedSeverity severity,
        string reasonMessage,
        DateTimeOffset now)
    {
        var trimmed = term?.Trim() ?? string.Empty;
        var normalized = TrustTextNormalizer.Normalize(trimmed);
        if (trimmed.Length is < 2 or > 80 || normalized.Length < 2)
        {
            return TrustErrors.TermInvalid;
        }

        var reason = string.IsNullOrWhiteSpace(reasonMessage)
            ? $"Anúncio bloqueado por conter item proibido ({trimmed})."
            : reasonMessage.Trim();

        return new ProhibitedTerm(Ids.New())
        {
            Term = trimmed,
            NormalizedTerm = normalized,
            CategoryGroup = string.IsNullOrWhiteSpace(categoryGroup) ? "geral" : categoryGroup.Trim(),
            Severity = severity,
            ReasonMessage = reason.Length > 300 ? reason[..300] : reason,
            Active = true,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    public Result Update(string term, string categoryGroup, ProhibitedSeverity severity, string reasonMessage, bool active, DateTimeOffset now)
    {
        var trimmed = term?.Trim() ?? string.Empty;
        var normalized = TrustTextNormalizer.Normalize(trimmed);
        if (trimmed.Length is < 2 or > 80 || normalized.Length < 2)
        {
            return TrustErrors.TermInvalid;
        }

        Term = trimmed;
        NormalizedTerm = normalized;
        CategoryGroup = string.IsNullOrWhiteSpace(categoryGroup) ? "geral" : categoryGroup.Trim();
        Severity = severity;
        ReasonMessage = string.IsNullOrWhiteSpace(reasonMessage) ? ReasonMessage : reasonMessage.Trim();
        if (ReasonMessage.Length > 300)
        {
            ReasonMessage = ReasonMessage[..300];
        }

        Active = active;
        Version++;
        UpdatedAt = now;
        return Result.Success();
    }

    public void Deactivate(DateTimeOffset now)
    {
        Active = false;
        Version++;
        UpdatedAt = now;
    }
}

public sealed class ProhibitedTermHistory : Entity<Guid>
{
    private ProhibitedTermHistory()
    {
    }

    public Guid TermId { get; private set; }

    public int Version { get; private set; }

    public string Action { get; private set; } = string.Empty;

    public Guid? ActorAccountId { get; private set; }

    public string SnapshotJson { get; private set; } = "{}";

    public DateTimeOffset OccurredAt { get; private set; }

    public static ProhibitedTermHistory Record(
        Guid termId,
        int version,
        string action,
        Guid? actorAccountId,
        string snapshotJson,
        DateTimeOffset now) => new()
        {
            Id = Ids.New(),
            TermId = termId,
            Version = version,
            Action = action,
            ActorAccountId = actorAccountId,
            SnapshotJson = snapshotJson,
            OccurredAt = now,
        };
}

/// <summary>Caso na fila humana de moderação com SLA (CA-TNS-01, RN-TNS-03/05).</summary>
public sealed class ModerationCase : AggregateRoot<Guid>
{
    private ModerationCase()
    {
    }

    private ModerationCase(Guid id) : base(id)
    {
    }

    public string TargetType { get; private set; } = string.Empty;

    public Guid TargetId { get; private set; }

    public Guid OwnerAccountId { get; private set; }

    public string Source { get; private set; } = string.Empty;

    public string RuleCode { get; private set; } = string.Empty;

    public string Summary { get; private set; } = string.Empty;

    public string EvidenceJson { get; private set; } = "{}";

    public ModerationPriority Priority { get; private set; }

    public ModerationCaseStatus Status { get; private set; }

    public DateTimeOffset SlaDueAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    public static ModerationCase Open(
        string targetType,
        Guid targetId,
        Guid ownerAccountId,
        string source,
        string ruleCode,
        string summary,
        string evidenceJson,
        ModerationPriority priority,
        DateTimeOffset slaDueAt,
        DateTimeOffset now) => new(Ids.New())
        {
            TargetType = targetType,
            TargetId = targetId,
            OwnerAccountId = ownerAccountId,
            Source = source,
            RuleCode = ruleCode,
            Summary = summary.Length > 400 ? summary[..400] : summary,
            EvidenceJson = string.IsNullOrWhiteSpace(evidenceJson) ? "{}" : evidenceJson,
            Priority = priority,
            Status = ModerationCaseStatus.Open,
            SlaDueAt = slaDueAt,
            CreatedAt = now,
        };

    public void Escalate(string summary, string evidenceJson, DateTimeOffset slaDueAt)
    {
        Priority = ModerationPriority.High;
        Summary = summary.Length > 400 ? summary[..400] : summary;
        EvidenceJson = string.IsNullOrWhiteSpace(evidenceJson) ? EvidenceJson : evidenceJson;
        if (slaDueAt < SlaDueAt)
        {
            SlaDueAt = slaDueAt;
        }
    }

    public Result Resolve(DateTimeOffset now)
    {
        if (Status == ModerationCaseStatus.Resolved)
        {
            return TrustErrors.CaseAlreadyResolved;
        }

        Status = ModerationCaseStatus.Resolved;
        ResolvedAt = now;
        return Result.Success();
    }
}

/// <summary>Registro imutável de decisão de moderação (RN-TNS-05: quem, quando, regra/motivo e evidência).</summary>
public sealed class ModerationDecision : Entity<Guid>
{
    private ModerationDecision()
    {
    }

    public Guid? CaseId { get; private set; }

    public string TargetType { get; private set; } = string.Empty;

    public Guid TargetId { get; private set; }

    public Guid? ActorAccountId { get; private set; }

    public string Action { get; private set; } = string.Empty;

    public string RuleCode { get; private set; } = string.Empty;

    public string Reason { get; private set; } = string.Empty;

    public string EvidenceJson { get; private set; } = "{}";

    public DateTimeOffset DecidedAt { get; private set; }

    public static ModerationDecision Record(
        Guid? caseId,
        string targetType,
        Guid targetId,
        Guid? actorAccountId,
        string action,
        string ruleCode,
        string reason,
        string evidenceJson,
        DateTimeOffset now) => new()
        {
            Id = Ids.New(),
            CaseId = caseId,
            TargetType = targetType,
            TargetId = targetId,
            ActorAccountId = actorAccountId,
            Action = action,
            RuleCode = ruleCode,
            Reason = reason.Length > 400 ? reason[..400] : reason,
            EvidenceJson = string.IsNullOrWhiteSpace(evidenceJson) ? "{}" : evidenceJson,
            DecidedAt = now,
        };
}

/// <summary>Denúncia de anúncio, loja, conta, mensagem ou avaliação (RN-TNS-03).</summary>
public sealed class TrustReport : Entity<Guid>
{
    public static readonly IReadOnlySet<string> ValidTargetTypes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "listing", "seller", "account", "message", "review" };

    public static readonly IReadOnlySet<string> ValidReasons =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "prohibited_item", "scam", "counterfeit", "wrong_category", "offensive", "duplicate", "other" };

    private TrustReport()
    {
    }

    public string TargetType { get; private set; } = string.Empty;

    public Guid TargetId { get; private set; }

    public Guid ReporterAccountId { get; private set; }

    public string Reason { get; private set; } = string.Empty;

    public string? Details { get; private set; }

    public string Status { get; private set; } = "open";

    public DateTimeOffset CreatedAt { get; private set; }

    public static Result<TrustReport> Create(
        string targetType,
        Guid targetId,
        Guid reporterAccountId,
        string reason,
        string? details,
        DateTimeOffset now)
    {
        var tt = targetType?.Trim().ToLowerInvariant() ?? string.Empty;
        var r = reason?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!ValidTargetTypes.Contains(tt) || !ValidReasons.Contains(r) || targetId == Guid.Empty)
        {
            return TrustErrors.ReportTargetInvalid;
        }

        var d = string.IsNullOrWhiteSpace(details) ? null : details.Trim();
        if (d is { Length: > 500 })
        {
            d = d[..500];
        }

        return new TrustReport
        {
            Id = Ids.New(),
            TargetType = tt,
            TargetId = targetId,
            ReporterAccountId = reporterAccountId,
            Reason = r,
            Details = d,
            Status = "open",
            CreatedAt = now,
        };
    }

    public void MarkReviewed() => Status = "reviewed";
}

/// <summary>Recurso de anunciante contra recusa ou despublicação (SPEC-TNS-001, E2E Fluxo 10).</summary>
public sealed class ModerationAppeal : AggregateRoot<Guid>
{
    private ModerationAppeal()
    {
    }

    private ModerationAppeal(Guid id) : base(id)
    {
    }

    public Guid AccountId { get; private set; }

    public string TargetType { get; private set; } = string.Empty;

    public Guid TargetId { get; private set; }

    public Guid? CaseId { get; private set; }

    public string Justification { get; private set; } = string.Empty;

    public AppealStatus Status { get; private set; }

    public string? ResolutionNote { get; private set; }

    public Guid? DecidedByAccountId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    public static Result<ModerationAppeal> Open(
        Guid accountId,
        string targetType,
        Guid targetId,
        Guid? caseId,
        string justification,
        DateTimeOffset now)
    {
        var text = justification?.Trim() ?? string.Empty;
        if (text.Length is < 10 or > 1000)
        {
            return TrustErrors.JustificationRequired;
        }

        return new ModerationAppeal(Ids.New())
        {
            AccountId = accountId,
            TargetType = targetType,
            TargetId = targetId,
            CaseId = caseId,
            Justification = text,
            Status = AppealStatus.Open,
            CreatedAt = now,
        };
    }

    public Result Decide(bool approve, string note, Guid actorAccountId, DateTimeOffset now)
    {
        if (Status != AppealStatus.Open)
        {
            return TrustErrors.AppealAlreadyDecided;
        }

        var reason = note?.Trim() ?? string.Empty;
        if (reason.Length < 3)
        {
            return TrustErrors.ReasonRequired;
        }

        Status = approve ? AppealStatus.Approved : AppealStatus.Rejected;
        ResolutionNote = reason.Length > 400 ? reason[..400] : reason;
        DecidedByAccountId = actorAccountId;
        DecidedAt = now;
        return Result.Success();
    }
}

/// <summary>Sanção gradual em conta (RN-TNS-06: aviso, limite, suspensão ou banimento).</summary>
public sealed class AccountSanction : AggregateRoot<Guid>
{
    private AccountSanction()
    {
    }

    private AccountSanction(Guid id) : base(id)
    {
    }

    public Guid AccountId { get; private set; }

    public SanctionKind Kind { get; private set; }

    public string Reason { get; private set; } = string.Empty;

    public Guid? ActorAccountId { get; private set; }

    public DateTimeOffset? ExpiresAt { get; private set; }

    public bool Active { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static Result<AccountSanction> Create(
        Guid accountId,
        SanctionKind kind,
        string reason,
        Guid? actorAccountId,
        DateTimeOffset? expiresAt,
        DateTimeOffset now)
    {
        var r = reason?.Trim() ?? string.Empty;
        if (r.Length < 3)
        {
            return TrustErrors.ReasonRequired;
        }

        return new AccountSanction(Ids.New())
        {
            AccountId = accountId,
            Kind = kind,
            Reason = r.Length > 400 ? r[..400] : r,
            ActorAccountId = actorAccountId,
            ExpiresAt = expiresAt,
            Active = true,
            CreatedAt = now,
        };
    }

    public bool IsEffectiveAt(DateTimeOffset now) => Active && (ExpiresAt is null || ExpiresAt > now);

    public void Revoke() => Active = false;
}

/// <summary>Hash SHA-256 de telefone, CPF ou deviceId de conta banida (RN-TNS-06, LGPD).</summary>
public sealed class BanIdentifier : Entity<Guid>
{
    private BanIdentifier()
    {
    }

    public Guid SanctionId { get; private set; }

    public BanIdentifierKind Kind { get; private set; }

    public string ValueHash { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public static BanIdentifier Create(Guid sanctionId, BanIdentifierKind kind, string rawValue, DateTimeOffset now) => new()
    {
        Id = Ids.New(),
        SanctionId = sanctionId,
        Kind = kind,
        ValueHash = TrustTextNormalizer.HashIdentifier(kind, rawValue),
        CreatedAt = now,
    };
}

/// <summary>Sinal de risco registrado por conta (RN-TNS-04/07, CA-TNS-02).</summary>
public sealed class RiskSignal : Entity<Guid>
{
    private RiskSignal()
    {
    }

    public Guid AccountId { get; private set; }

    public string Kind { get; private set; } = string.Empty;

    public string Severity { get; private set; } = "low";

    public string DetailsJson { get; private set; } = "{}";

    public DateTimeOffset OccurredAt { get; private set; }

    public static RiskSignal Record(Guid accountId, string kind, string severity, string detailsJson, DateTimeOffset now) => new()
    {
        Id = Ids.New(),
        AccountId = accountId,
        Kind = kind,
        Severity = severity,
        DetailsJson = string.IsNullOrWhiteSpace(detailsJson) ? "{}" : detailsJson,
        OccurredAt = now,
    };
}
