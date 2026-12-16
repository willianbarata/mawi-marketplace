using System.Text.Json;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Listings.Contracts;
using Mawi.Market.Modules.Trust.Contracts;
using Mawi.Market.Modules.Trust.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace Mawi.Market.Modules.Trust.Application;

public sealed class TrustOptions
{
    public const string Section = "Trust";

    public int AutoUnpublishReportThreshold { get; set; } = 3;

    public double PriceAnomalyRatio { get; set; } = 0.25;

    public int PriceMedianMinSample { get; set; } = 3;

    public int HighPrioritySlaHours { get; set; } = 4;

    public int StandardSlaHours { get; set; } = 12;

    public int PfMonthlySalesSoftLimit { get; set; } = 5;

    public int PfMonthlySalesHardLimit { get; set; } = 10;

    public Dictionary<string, int> PfMonthlySalesSoftLimitByCity { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public (int Soft, int Hard) GetPfLimits(string? city)
    {
        if (!string.IsNullOrWhiteSpace(city) && PfMonthlySalesSoftLimitByCity.TryGetValue(city.Trim(), out var softOverride) && softOverride > 0)
        {
            return (softOverride, softOverride * 2);
        }

        return (PfMonthlySalesSoftLimit, PfMonthlySalesHardLimit);
    }
}

public interface ITrustStore
{
    Task<IReadOnlyList<ProhibitedTerm>> ListTermsAsync(bool activeOnly, CancellationToken cancellationToken);

    Task<ProhibitedTerm?> GetTermAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> TermExistsAsync(string normalizedTerm, Guid? excludeId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ProhibitedTermHistory>> ListTermHistoryAsync(Guid termId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ModerationCase>> ListCasesAsync(ModerationCaseStatus? status, CancellationToken cancellationToken);

    Task<ModerationCase?> GetCaseAsync(Guid id, CancellationToken cancellationToken);

    Task<ModerationCase?> FindOpenCaseAsync(string targetType, Guid targetId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ModerationDecision>> ListDecisionsForTargetAsync(string targetType, Guid targetId, CancellationToken cancellationToken);

    Task<bool> HasReportedAsync(string targetType, Guid targetId, Guid reporterAccountId, CancellationToken cancellationToken);

    Task<int> CountDistinctReportersAsync(string targetType, Guid targetId, CancellationToken cancellationToken);

    Task<IReadOnlyList<TrustReport>> ListReportsForTargetAsync(string targetType, Guid targetId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ModerationAppeal>> ListAppealsAsync(AppealStatus? status, Guid? accountId, CancellationToken cancellationToken);

    Task<ModerationAppeal?> GetAppealAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> HasOpenAppealAsync(string targetType, Guid targetId, CancellationToken cancellationToken);

    Task<IReadOnlyList<AccountSanction>> ListSanctionsAsync(Guid? accountId, bool activeOnly, CancellationToken cancellationToken);

    Task<bool> IsBanHashPresentAsync(BanIdentifierKind kind, string valueHash, CancellationToken cancellationToken);

    Task<IReadOnlyList<RiskSignal>> ListRiskSignalsAsync(Guid? accountId, int limit, CancellationToken cancellationToken);

    void AddTerm(ProhibitedTerm term);

    void AddTermHistory(ProhibitedTermHistory history);

    void AddCase(ModerationCase moderationCase);

    void AddDecision(ModerationDecision decision);

    void AddReport(TrustReport report);

    void AddAppeal(ModerationAppeal appeal);

    void AddSanction(AccountSanction sanction);

    void AddBanIdentifier(BanIdentifier identifier);

    void AddRiskSignal(RiskSignal signal);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

// ---------- DTOs ----------

public sealed record ProhibitedTermDto(
    Guid Id,
    string Term,
    string CategoryGroup,
    string Severity,
    string ReasonMessage,
    bool Active,
    int Version,
    DateTimeOffset UpdatedAt);

public sealed record ProhibitedTermHistoryDto(
    Guid Id,
    int Version,
    string Action,
    Guid? ActorAccountId,
    string SnapshotJson,
    DateTimeOffset OccurredAt);

public sealed record ModerationCaseDto(
    Guid Id,
    string TargetType,
    Guid TargetId,
    Guid OwnerAccountId,
    string Source,
    string RuleCode,
    string Summary,
    string EvidenceJson,
    string Priority,
    string Status,
    DateTimeOffset SlaDueAt,
    bool SlaBreached,
    int ReportCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ResolvedAt);

public sealed record ModerationDecisionDto(
    Guid Id,
    Guid? CaseId,
    string TargetType,
    Guid TargetId,
    Guid? ActorAccountId,
    string Action,
    string RuleCode,
    string Reason,
    string EvidenceJson,
    DateTimeOffset DecidedAt);

public sealed record TrustReportResultDto(
    Guid ReportId,
    int TotalDistinctReports,
    bool AutoUnpublished);

public sealed record AppealDto(
    Guid Id,
    Guid AccountId,
    string TargetType,
    Guid TargetId,
    Guid? CaseId,
    string Justification,
    string Status,
    string? ResolutionNote,
    Guid? DecidedByAccountId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DecidedAt);

public sealed record SanctionDto(
    Guid Id,
    Guid AccountId,
    string Kind,
    string Reason,
    Guid? ActorAccountId,
    DateTimeOffset? ExpiresAt,
    bool Active,
    DateTimeOffset CreatedAt);

public sealed record RiskSignalDto(
    Guid Id,
    Guid AccountId,
    string Kind,
    string Severity,
    string DetailsJson,
    DateTimeOffset OccurredAt);

public sealed record MyTrustStatusDto(
    int MonthlySalesCount,
    int SoftLimit,
    int HardLimit,
    bool ProfessionalHint,
    bool ProfessionalRequired,
    IReadOnlyList<SanctionDto> ActiveSanctions);

internal static class TrustMap
{
    public static string SeverityName(ProhibitedSeverity s) => s == ProhibitedSeverity.Block ? "block" : "review";

    public static ProhibitedSeverity? ParseSeverity(string? raw) => (raw ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "block" => ProhibitedSeverity.Block,
        "review" => ProhibitedSeverity.Review,
        _ => null,
    };

    public static string SanctionKindName(SanctionKind k) => k switch
    {
        SanctionKind.Warning => "warning",
        SanctionKind.ListingLimit => "listing_limit",
        SanctionKind.Suspension => "suspension",
        SanctionKind.Ban => "ban",
        _ => "warning",
    };

    public static SanctionKind? ParseSanctionKind(string? raw) => (raw ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "warning" => SanctionKind.Warning,
        "listing_limit" => SanctionKind.ListingLimit,
        "suspension" => SanctionKind.Suspension,
        "ban" => SanctionKind.Ban,
        _ => null,
    };

    public static ProhibitedTermDto Term(ProhibitedTerm t) => new(
        t.Id,
        t.Term,
        t.CategoryGroup,
        SeverityName(t.Severity),
        t.ReasonMessage,
        t.Active,
        t.Version,
        t.UpdatedAt);

    public static AppealDto Appeal(ModerationAppeal a) => new(
        a.Id,
        a.AccountId,
        a.TargetType,
        a.TargetId,
        a.CaseId,
        a.Justification,
        a.Status switch { AppealStatus.Approved => "approved", AppealStatus.Rejected => "rejected", _ => "open" },
        a.ResolutionNote,
        a.DecidedByAccountId,
        a.CreatedAt,
        a.DecidedAt);

    public static SanctionDto Sanction(AccountSanction s) => new(
        s.Id,
        s.AccountId,
        SanctionKindName(s.Kind),
        s.Reason,
        s.ActorAccountId,
        s.ExpiresAt,
        s.Active,
        s.CreatedAt);

    public static ModerationCaseDto Case(ModerationCase c, int reportCount, DateTimeOffset now) => new(
        c.Id,
        c.TargetType,
        c.TargetId,
        c.OwnerAccountId,
        c.Source,
        c.RuleCode,
        c.Summary,
        c.EvidenceJson,
        c.Priority == ModerationPriority.High ? "high" : "normal",
        c.Status == ModerationCaseStatus.Open ? "open" : "resolved",
        c.SlaDueAt,
        c.Status == ModerationCaseStatus.Open && now > c.SlaDueAt,
        reportCount,
        c.CreatedAt,
        c.ResolvedAt);

    public static string TermSnapshotJson(ProhibitedTerm t) => JsonSerializer.Serialize(new
    {
        t.Term,
        t.CategoryGroup,
        severity = SeverityName(t.Severity),
        t.ReasonMessage,
        t.Active,
        t.Version,
    });
}

/// <summary>Motor de regras automáticas do módulo trust (RN-TNS-01, CA-TNS-01, RN-TNS-06/07).</summary>
public sealed class TrustModerationEngine(
    ITrustStore store,
    IListingModerationCallback listings,
    IProfessionalPlanDirectory proPlans,
    TrustOptions options,
    IEventBus bus,
    IAuditTrail audit,
    IClock clock,
    ILogger<TrustModerationEngine> logger)
{
    public async Task<ListingModerationDecision> EvaluateListingAsync(ListingModerationInput input, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;

        // 1) Sanções ativas na conta do anunciante (RN-TNS-06)
        var sanctions = await store.ListSanctionsAsync(input.OwnerAccountId, activeOnly: true, cancellationToken);
        var effective = sanctions.Where(s => s.IsEffectiveAt(now)).ToList();
        if (effective.Any(s => s.Kind is SanctionKind.Ban or SanctionKind.Suspension))
        {
            return new ListingModerationDecision(
                ListingModerationOutcome.Blocked,
                "Sua conta está temporariamente impedida de publicar anúncios.",
                "trust.account_sanctioned");
        }

        if (effective.Any(s => s.Kind == SanctionKind.ListingLimit) && input.ActiveListingsCount >= 1)
        {
            return new ListingModerationDecision(
                ListingModerationOutcome.Blocked,
                "Sua conta está sob limite preventivo de 1 anúncio ativo por vez.",
                "trust.listing_limit_sanction");
        }

        // 2) Habitualidade PF -> profissional (RN-TNS-07): isento com Plano Profissional ativo (SPEC-ADS-001)
        var proPlan = await proPlans.GetActivePlanAsync(input.OwnerAccountId, cancellationToken);
        var (softLimit, hardLimit) = options.GetPfLimits(input.City);
        var sales30d = proPlan is { IsActive: true }
            ? 0
            : await listings.CountOwnerSalesSinceAsync(input.OwnerAccountId, now.AddDays(-30), cancellationToken);
        if (sales30d >= hardLimit)
        {
            var evidence = JsonSerializer.Serialize(new { sales30d, softLimit, hardLimit, input.City });
            store.AddRiskSignal(RiskSignal.Record(input.OwnerAccountId, "pf_sales_hard_limit", "high", evidence, now));
            await store.SaveChangesAsync(cancellationToken);
            return new ListingModerationDecision(
                ListingModerationOutcome.Blocked,
                $"Você atingiu {sales30d} vendas em 30 dias. Para continuar anunciando com este volume, ative o plano profissional (RN-TNS-07).",
                "trust.professional_required");
        }

        if (sales30d >= softLimit)
        {
            var evidence = JsonSerializer.Serialize(new { sales30d, softLimit, hardLimit, input.City });
            store.AddRiskSignal(RiskSignal.Record(input.OwnerAccountId, "pf_sales_soft_limit", "medium", evidence, now));
        }

        // 3) Lista versionada de termos proibidos (RN-TNS-01 / RN-TNS-02)
        var terms = await store.ListTermsAsync(activeOnly: true, cancellationToken);
        var normalizedText = TrustTextNormalizer.Normalize($"{input.Title} {input.Description}");
        var matchedBlock = terms.FirstOrDefault(t => t.Severity == ProhibitedSeverity.Block && TrustTextNormalizer.ContainsTerm(normalizedText, t.NormalizedTerm));
        if (matchedBlock is not null)
        {
            var evidence = JsonSerializer.Serialize(new
            {
                matchedTerm = matchedBlock.Term,
                termVersion = matchedBlock.Version,
                categoryGroup = matchedBlock.CategoryGroup,
                title = input.Title,
            });
            store.AddDecision(ModerationDecision.Record(
                null,
                "listing",
                input.ListingId,
                null,
                "auto_reject",
                "prohibited_term",
                matchedBlock.ReasonMessage,
                evidence,
                now));
            store.AddRiskSignal(RiskSignal.Record(input.OwnerAccountId, "prohibited_term_attempt", "high", evidence, now));
            audit.Record(new AuditChange(null, "listing", input.ListingId, "trust.auto_reject", After: new Dictionary<string, string?> { ["term"] = matchedBlock.Term }));
            await store.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Anúncio {ListingId} recusado automaticamente por termo proibido '{Term}'", input.ListingId, matchedBlock.Term);
            return new ListingModerationDecision(ListingModerationOutcome.Rejected, matchedBlock.ReasonMessage, "trust.prohibited_term");
        }

        var matchedReview = terms.FirstOrDefault(t => t.Severity == ProhibitedSeverity.Review && TrustTextNormalizer.ContainsTerm(normalizedText, t.NormalizedTerm));
        if (matchedReview is not null)
        {
            var evidence = JsonSerializer.Serialize(new
            {
                matchedTerm = matchedReview.Term,
                termVersion = matchedReview.Version,
                title = input.Title,
            });
            await OpenOrEscalateCaseAsync(
                input.ListingId,
                input.OwnerAccountId,
                "auto_term",
                "review_term",
                $"Termo sensível '{matchedReview.Term}' detectado em '{input.Title}'.",
                evidence,
                ModerationPriority.Normal,
                now,
                cancellationToken);
            return new ListingModerationDecision(ListingModerationOutcome.PendingReview, matchedReview.ReasonMessage, "trust.review_term");
        }

        // 4) Preço muito abaixo da mediana da categoria ou piso de referência (CA-TNS-01)
        var categoryPrices = await listings.GetPublishedPricesInCategoryAsync(input.CategoryId, input.ListingId, cancellationToken);
        var (isAnomaly, referenceCents, summary) = PriceAnomalyRules.Evaluate(
            input.Title,
            input.PriceCents,
            categoryPrices,
            options.PriceAnomalyRatio,
            options.PriceMedianMinSample);
        if (isAnomaly)
        {
            var evidence = JsonSerializer.Serialize(new
            {
                title = input.Title,
                priceCents = input.PriceCents,
                referenceCents,
                sampleCount = categoryPrices.Count,
            });
            await OpenOrEscalateCaseAsync(
                input.ListingId,
                input.OwnerAccountId,
                "auto_price",
                "price_anomaly",
                summary!,
                evidence,
                ModerationPriority.High,
                now,
                cancellationToken);
            logger.LogInformation("Anúncio {ListingId} enviado à fila humana por anomalia de preço ({PriceCents} vs ref {ReferenceCents})", input.ListingId, input.PriceCents, referenceCents);
            return new ListingModerationDecision(ListingModerationOutcome.PendingReview, summary, "trust.price_anomaly");
        }

        if (sales30d >= softLimit)
        {
            await store.SaveChangesAsync(cancellationToken);
        }

        return new ListingModerationDecision(ListingModerationOutcome.Approved);
    }

    public async Task<TextSafetyResult> AnalyzeTextAsync(
        Guid senderAccountId,
        string text,
        string context,
        Guid? referenceId,
        CancellationToken cancellationToken)
    {
        var result = TextSafetyRules.Analyze(text);
        if (result.Alerts.Count > 0)
        {
            var highest = result.Alerts.Any(a => a.Severity == "high")
                ? "high"
                : result.Alerts.Any(a => a.Severity == "medium") ? "medium" : "low";
            var details = JsonSerializer.Serialize(new
            {
                context,
                referenceId,
                alerts = result.Alerts.Select(a => a.Code).ToArray(),
            });
            store.AddRiskSignal(RiskSignal.Record(senderAccountId, "chat_safety_alert", highest, details, clock.UtcNow));
            await store.SaveChangesAsync(cancellationToken);
        }

        return result;
    }

    private async Task OpenOrEscalateCaseAsync(
        Guid listingId,
        Guid ownerAccountId,
        string source,
        string ruleCode,
        string summary,
        string evidenceJson,
        ModerationPriority priority,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var slaDue = now.AddHours(priority == ModerationPriority.High ? options.HighPrioritySlaHours : options.StandardSlaHours);
        var existing = await store.FindOpenCaseAsync("listing", listingId, cancellationToken);
        Guid caseId;
        if (existing is null)
        {
            var mc = ModerationCase.Open("listing", listingId, ownerAccountId, source, ruleCode, summary, evidenceJson, priority, slaDue, now);
            store.AddCase(mc);
            caseId = mc.Id;
            bus.Publish(new ModerationCaseOpenedIntegrationEvent(mc.Id, "listing", listingId, ruleCode, priority == ModerationPriority.High ? "high" : "normal"));
        }
        else
        {
            existing.Escalate(summary, evidenceJson, slaDue);
            caseId = existing.Id;
        }

        store.AddDecision(ModerationDecision.Record(caseId, "listing", listingId, null, "hold_for_review", ruleCode, summary, evidenceJson, now));
        await store.SaveChangesAsync(cancellationToken);
    }
}

// ---------- Comandos e consultas de usuário ----------

public sealed record CreateReportCommand(string TargetType, Guid TargetId, string Reason, string? Details) : ICommand<TrustReportResultDto>;

internal sealed class CreateReportHandler(
    ITrustStore store,
    IListingModerationCallback listings,
    TrustOptions options,
    ICurrentUser user,
    IEventBus bus,
    IAuditTrail audit,
    IClock clock)
    : ICommandHandler<CreateReportCommand, TrustReportResultDto>
{
    public async Task<Result<TrustReportResultDto>> Handle(CreateReportCommand request, CancellationToken cancellationToken)
    {
        var reporterId = user.UserId!.Value;
        var now = clock.UtcNow;
        var created = TrustReport.Create(request.TargetType, request.TargetId, reporterId, request.Reason, request.Details, now);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var report = created.Value;
        ListingModerationSnapshot? listing = null;
        if (report.TargetType == "listing")
        {
            listing = await listings.GetListingAsync(report.TargetId, cancellationToken);
            if (listing is null)
            {
                return TrustErrors.ListingNotFound;
            }

            if (listing.OwnerAccountId == reporterId)
            {
                return TrustErrors.CannotReportOwnListing;
            }
        }

        if (await store.HasReportedAsync(report.TargetType, report.TargetId, reporterId, cancellationToken))
        {
            return TrustErrors.AlreadyReported;
        }

        store.AddReport(report);
        await store.SaveChangesAsync(cancellationToken);

        var distinctCount = await store.CountDistinctReportersAsync(report.TargetType, report.TargetId, cancellationToken);
        var autoUnpublished = false;

        if (report.TargetType == "listing" && listing is not null && distinctCount >= options.AutoUnpublishReportThreshold)
        {
            if (listing.Status == "published")
            {
                autoUnpublished = await listings.ApplyActionAsync(
                    listing.ListingId,
                    ListingModerationAction.UnpublishForReview,
                    "Anúncio retirado temporariamente para revisão após denúncias.",
                    cancellationToken);
            }

            var evidence = JsonSerializer.Serialize(new
            {
                distinctReports = distinctCount,
                lastReason = report.Reason,
                title = listing.Title,
            });
            var slaDue = now.AddHours(options.HighPrioritySlaHours);
            var existing = await store.FindOpenCaseAsync("listing", listing.ListingId, cancellationToken);
            Guid caseId;
            if (existing is null)
            {
                var mc = ModerationCase.Open(
                    "listing",
                    listing.ListingId,
                    listing.OwnerAccountId,
                    "reports",
                    "reports_threshold",
                    $"Anúncio '{listing.Title}' atingiu {distinctCount} denúncias de usuários distintos.",
                    evidence,
                    ModerationPriority.High,
                    slaDue,
                    now);
                store.AddCase(mc);
                caseId = mc.Id;
                bus.Publish(new ModerationCaseOpenedIntegrationEvent(mc.Id, "listing", listing.ListingId, "reports_threshold", "high"));
            }
            else
            {
                existing.Escalate($"Anúncio '{listing.Title}' atingiu {distinctCount} denúncias de usuários distintos.", evidence, slaDue);
                caseId = existing.Id;
            }

            store.AddDecision(ModerationDecision.Record(
                caseId,
                "listing",
                listing.ListingId,
                null,
                "auto_unpublish",
                "reports_threshold",
                $"Despublicado automaticamente ao atingir {distinctCount} denúncias distintas (RN-TNS-03).",
                evidence,
                now));
            audit.Record(new AuditChange(null, "listing", listing.ListingId, "trust.auto_unpublish_reports", After: new Dictionary<string, string?> { ["distinctReports"] = distinctCount.ToString() }));
            await store.SaveChangesAsync(cancellationToken);
        }

        return new TrustReportResultDto(report.Id, distinctCount, autoUnpublished);
    }
}

public sealed record AnalyzeTextCommand(string Text, string? Context, Guid? ReferenceId) : ICommand<TextSafetyResult>;

internal sealed class AnalyzeTextHandler(TrustModerationEngine engine, ICurrentUser user)
    : ICommandHandler<AnalyzeTextCommand, TextSafetyResult>
{
    public async Task<Result<TextSafetyResult>> Handle(AnalyzeTextCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Text))
        {
            return TrustErrors.TextRequired;
        }

        var res = await engine.AnalyzeTextAsync(
            user.UserId!.Value,
            request.Text,
            string.IsNullOrWhiteSpace(request.Context) ? "chat" : request.Context.Trim(),
            request.ReferenceId,
            cancellationToken);
        return res;
    }
}

public sealed record ListMyAppealsQuery : IQuery<IReadOnlyList<AppealDto>>;

internal sealed class ListMyAppealsHandler(ITrustStore store, ICurrentUser user)
    : IQueryHandler<ListMyAppealsQuery, IReadOnlyList<AppealDto>>
{
    public async Task<Result<IReadOnlyList<AppealDto>>> Handle(ListMyAppealsQuery request, CancellationToken cancellationToken)
    {
        var items = await store.ListAppealsAsync(null, user.UserId!.Value, cancellationToken);
        return items.Select(TrustMap.Appeal).ToList();
    }
}

public sealed record CreateAppealCommand(Guid ListingId, string Justification) : ICommand<AppealDto>;

internal sealed class CreateAppealHandler(
    ITrustStore store,
    IListingModerationCallback listings,
    ICurrentUser user,
    IClock clock)
    : ICommandHandler<CreateAppealCommand, AppealDto>
{
    public async Task<Result<AppealDto>> Handle(CreateAppealCommand request, CancellationToken cancellationToken)
    {
        var ownerId = user.UserId!.Value;
        var listing = await listings.GetListingAsync(request.ListingId, cancellationToken);
        if (listing is null || listing.OwnerAccountId != ownerId)
        {
            return TrustErrors.ListingNotFound;
        }

        if (listing.Status is not ("rejected" or "under_review"))
        {
            return TrustErrors.AppealNotEligible;
        }

        if (await store.HasOpenAppealAsync("listing", listing.ListingId, cancellationToken))
        {
            return TrustErrors.AppealAlreadyOpen;
        }

        var openCase = await store.FindOpenCaseAsync("listing", listing.ListingId, cancellationToken);
        var appeal = ModerationAppeal.Open(ownerId, "listing", listing.ListingId, openCase?.Id, request.Justification, clock.UtcNow);
        if (appeal.IsFailure)
        {
            return appeal.Error;
        }

        store.AddAppeal(appeal.Value);
        await store.SaveChangesAsync(cancellationToken);
        return TrustMap.Appeal(appeal.Value);
    }
}

public sealed record GetMyTrustStatusQuery(string? City = null) : IQuery<MyTrustStatusDto>;

internal sealed class GetMyTrustStatusHandler(
    ITrustStore store,
    IListingModerationCallback listings,
    TrustOptions options,
    ICurrentUser user,
    IClock clock)
    : IQueryHandler<GetMyTrustStatusQuery, MyTrustStatusDto>
{
    public async Task<Result<MyTrustStatusDto>> Handle(GetMyTrustStatusQuery request, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var accountId = user.UserId!.Value;
        var (soft, hard) = options.GetPfLimits(request.City);
        var sales = await listings.CountOwnerSalesSinceAsync(accountId, now.AddDays(-30), cancellationToken);
        var sanctions = (await store.ListSanctionsAsync(accountId, activeOnly: true, cancellationToken))
            .Where(s => s.IsEffectiveAt(now))
            .Select(TrustMap.Sanction)
            .ToList();

        return new MyTrustStatusDto(sales, soft, hard, sales >= soft, sales >= hard, sanctions);
    }
}

// ---------- Backoffice: fila humana, recursos, termos proibidos e sanções ----------

public sealed record ListModerationCasesQuery(string? Status) : IQuery<IReadOnlyList<ModerationCaseDto>>;

internal sealed class ListModerationCasesHandler(ITrustStore store, IClock clock)
    : IQueryHandler<ListModerationCasesQuery, IReadOnlyList<ModerationCaseDto>>
{
    public async Task<Result<IReadOnlyList<ModerationCaseDto>>> Handle(ListModerationCasesQuery request, CancellationToken cancellationToken)
    {
        ModerationCaseStatus? filter = (request.Status ?? "open").Trim().ToLowerInvariant() switch
        {
            "all" => null,
            "resolved" => ModerationCaseStatus.Resolved,
            _ => ModerationCaseStatus.Open,
        };

        var cases = await store.ListCasesAsync(filter, cancellationToken);
        var now = clock.UtcNow;
        var result = new List<ModerationCaseDto>(cases.Count);
        foreach (var c in cases)
        {
            var reports = await store.CountDistinctReportersAsync(c.TargetType, c.TargetId, cancellationToken);
            result.Add(TrustMap.Case(c, reports, now));
        }

        return result;
    }
}

public sealed record DecideModerationCaseCommand(Guid CaseId, string Action, string Reason) : ICommand<ModerationCaseDto>;

internal sealed class DecideModerationCaseHandler(
    ITrustStore store,
    IListingModerationCallback listings,
    IAccountEnforcement enforcement,
    ICurrentUser user,
    IEventBus bus,
    IAuditTrail audit,
    IClock clock)
    : ICommandHandler<DecideModerationCaseCommand, ModerationCaseDto>
{
    public async Task<Result<ModerationCaseDto>> Handle(DecideModerationCaseCommand request, CancellationToken cancellationToken)
    {
        var mc = await store.GetCaseAsync(request.CaseId, cancellationToken);
        if (mc is null)
        {
            return TrustErrors.CaseNotFound;
        }

        var action = (request.Action ?? string.Empty).Trim().ToLowerInvariant();
        if (action is not ("approve" or "reject" or "remove" or "ban_owner"))
        {
            return TrustErrors.ActionInvalid;
        }

        var reason = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length < 3)
        {
            return TrustErrors.ReasonRequired;
        }

        var now = clock.UtcNow;
        var resolved = mc.Resolve(now);
        if (resolved.IsFailure)
        {
            return resolved.Error;
        }

        var actorId = user.UserId;
        if (mc.TargetType == "listing")
        {
            var listingAction = action switch
            {
                "approve" => ListingModerationAction.Approve,
                "reject" => ListingModerationAction.Reject,
                _ => ListingModerationAction.Remove,
            };
            await listings.ApplyActionAsync(mc.TargetId, listingAction, reason, cancellationToken);
            bus.Publish(new ListingModerationDecidedIntegrationEvent(mc.TargetId, mc.OwnerAccountId, action, reason));
        }

        foreach (var r in await store.ListReportsForTargetAsync(mc.TargetType, mc.TargetId, cancellationToken))
        {
            r.MarkReviewed();
        }

        if (action == "ban_owner")
        {
            await BanAccountHelper.ApplyBanAsync(store, enforcement, mc.OwnerAccountId, reason, actorId, now, bus, audit, cancellationToken);
        }

        store.AddDecision(ModerationDecision.Record(mc.Id, mc.TargetType, mc.TargetId, actorId, action, mc.RuleCode, reason, mc.EvidenceJson, now));
        audit.Record(new AuditChange(null, "moderation_case", mc.Id, $"trust.case.{action}", After: new Dictionary<string, string?> { ["reason"] = reason, ["targetId"] = mc.TargetId.ToString() }));
        await store.SaveChangesAsync(cancellationToken);

        var reportsCount = await store.CountDistinctReportersAsync(mc.TargetType, mc.TargetId, cancellationToken);
        return TrustMap.Case(mc, reportsCount, now);
    }
}

public sealed record ListTargetDecisionsQuery(string TargetType, Guid TargetId) : IQuery<IReadOnlyList<ModerationDecisionDto>>;

internal sealed class ListTargetDecisionsHandler(ITrustStore store)
    : IQueryHandler<ListTargetDecisionsQuery, IReadOnlyList<ModerationDecisionDto>>
{
    public async Task<Result<IReadOnlyList<ModerationDecisionDto>>> Handle(ListTargetDecisionsQuery request, CancellationToken cancellationToken)
    {
        var items = await store.ListDecisionsForTargetAsync(request.TargetType.Trim().ToLowerInvariant(), request.TargetId, cancellationToken);
        return items.Select(d => new ModerationDecisionDto(d.Id, d.CaseId, d.TargetType, d.TargetId, d.ActorAccountId, d.Action, d.RuleCode, d.Reason, d.EvidenceJson, d.DecidedAt)).ToList();
    }
}

public sealed record ListAppealsQuery(string? Status) : IQuery<IReadOnlyList<AppealDto>>;

internal sealed class ListAppealsHandler(ITrustStore store)
    : IQueryHandler<ListAppealsQuery, IReadOnlyList<AppealDto>>
{
    public async Task<Result<IReadOnlyList<AppealDto>>> Handle(ListAppealsQuery request, CancellationToken cancellationToken)
    {
        AppealStatus? filter = (request.Status ?? "open").Trim().ToLowerInvariant() switch
        {
            "all" => null,
            "approved" => AppealStatus.Approved,
            "rejected" => AppealStatus.Rejected,
            _ => AppealStatus.Open,
        };

        var items = await store.ListAppealsAsync(filter, null, cancellationToken);
        return items.Select(TrustMap.Appeal).ToList();
    }
}

public sealed record DecideAppealCommand(Guid AppealId, bool Approve, string Note) : ICommand<AppealDto>;

internal sealed class DecideAppealHandler(
    ITrustStore store,
    IListingModerationCallback listings,
    ICurrentUser user,
    IEventBus bus,
    IAuditTrail audit,
    IClock clock)
    : ICommandHandler<DecideAppealCommand, AppealDto>
{
    public async Task<Result<AppealDto>> Handle(DecideAppealCommand request, CancellationToken cancellationToken)
    {
        var appeal = await store.GetAppealAsync(request.AppealId, cancellationToken);
        if (appeal is null)
        {
            return TrustErrors.AppealNotFound;
        }

        var now = clock.UtcNow;
        var actorId = user.UserId!.Value;
        var decided = appeal.Decide(request.Approve, request.Note, actorId, now);
        if (decided.IsFailure)
        {
            return decided.Error;
        }

        if (appeal.TargetType == "listing")
        {
            if (request.Approve)
            {
                await listings.ApplyActionAsync(appeal.TargetId, ListingModerationAction.Approve, request.Note, cancellationToken);
                var openCase = await store.FindOpenCaseAsync("listing", appeal.TargetId, cancellationToken);
                openCase?.Resolve(now);
                bus.Publish(new ListingModerationDecidedIntegrationEvent(appeal.TargetId, appeal.AccountId, "appeal_approved", request.Note));
            }
            else
            {
                await listings.ApplyActionAsync(appeal.TargetId, ListingModerationAction.Reject, request.Note, cancellationToken);
                var openCase = await store.FindOpenCaseAsync("listing", appeal.TargetId, cancellationToken);
                openCase?.Resolve(now);
                bus.Publish(new ListingModerationDecidedIntegrationEvent(appeal.TargetId, appeal.AccountId, "appeal_rejected", request.Note));
            }
        }

        var evidence = JsonSerializer.Serialize(new { appealId = appeal.Id, appeal.Justification });
        store.AddDecision(ModerationDecision.Record(
            appeal.CaseId,
            appeal.TargetType,
            appeal.TargetId,
            actorId,
            request.Approve ? "appeal_approved" : "appeal_rejected",
            "appeal",
            request.Note.Trim(),
            evidence,
            now));
        audit.Record(new AuditChange(null, "moderation_appeal", appeal.Id, request.Approve ? "trust.appeal.approved" : "trust.appeal.rejected", After: new Dictionary<string, string?> { ["note"] = request.Note }));
        await store.SaveChangesAsync(cancellationToken);
        return TrustMap.Appeal(appeal);
    }
}

public sealed record ListProhibitedTermsQuery(bool ActiveOnly = false) : IQuery<IReadOnlyList<ProhibitedTermDto>>;

internal sealed class ListProhibitedTermsHandler(ITrustStore store)
    : IQueryHandler<ListProhibitedTermsQuery, IReadOnlyList<ProhibitedTermDto>>
{
    public async Task<Result<IReadOnlyList<ProhibitedTermDto>>> Handle(ListProhibitedTermsQuery request, CancellationToken cancellationToken) =>
        (await store.ListTermsAsync(request.ActiveOnly, cancellationToken)).Select(TrustMap.Term).ToList();
}

public sealed record CreateProhibitedTermCommand(string Term, string CategoryGroup, string Severity, string ReasonMessage)
    : ICommand<ProhibitedTermDto>;

internal sealed class CreateProhibitedTermHandler(ITrustStore store, ICurrentUser user, IAuditTrail audit, IClock clock)
    : ICommandHandler<CreateProhibitedTermCommand, ProhibitedTermDto>
{
    public async Task<Result<ProhibitedTermDto>> Handle(CreateProhibitedTermCommand request, CancellationToken cancellationToken)
    {
        var severity = TrustMap.ParseSeverity(request.Severity);
        if (severity is null)
        {
            return TrustErrors.ActionInvalid;
        }

        var now = clock.UtcNow;
        var created = ProhibitedTerm.Create(request.Term, request.CategoryGroup, severity.Value, request.ReasonMessage, now);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var term = created.Value;
        if (await store.TermExistsAsync(term.NormalizedTerm, null, cancellationToken))
        {
            return TrustErrors.TermDuplicate;
        }

        store.AddTerm(term);
        store.AddTermHistory(ProhibitedTermHistory.Record(term.Id, term.Version, "created", user.UserId, TrustMap.TermSnapshotJson(term), now));
        audit.Record(new AuditChange(null, "prohibited_term", term.Id, "trust.term.created", After: new Dictionary<string, string?> { ["term"] = term.Term }));
        await store.SaveChangesAsync(cancellationToken);
        return TrustMap.Term(term);
    }
}

public sealed record UpdateProhibitedTermCommand(Guid Id, string Term, string CategoryGroup, string Severity, string ReasonMessage, bool Active)
    : ICommand<ProhibitedTermDto>;

internal sealed class UpdateProhibitedTermHandler(ITrustStore store, ICurrentUser user, IAuditTrail audit, IClock clock)
    : ICommandHandler<UpdateProhibitedTermCommand, ProhibitedTermDto>
{
    public async Task<Result<ProhibitedTermDto>> Handle(UpdateProhibitedTermCommand request, CancellationToken cancellationToken)
    {
        var term = await store.GetTermAsync(request.Id, cancellationToken);
        if (term is null)
        {
            return TrustErrors.TermNotFound;
        }

        var severity = TrustMap.ParseSeverity(request.Severity);
        if (severity is null)
        {
            return TrustErrors.ActionInvalid;
        }

        var normalized = TrustTextNormalizer.Normalize(request.Term);
        if (await store.TermExistsAsync(normalized, term.Id, cancellationToken))
        {
            return TrustErrors.TermDuplicate;
        }

        var now = clock.UtcNow;
        var updated = term.Update(request.Term, request.CategoryGroup, severity.Value, request.ReasonMessage, request.Active, now);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        store.AddTermHistory(ProhibitedTermHistory.Record(term.Id, term.Version, "updated", user.UserId, TrustMap.TermSnapshotJson(term), now));
        audit.Record(new AuditChange(null, "prohibited_term", term.Id, "trust.term.updated", After: new Dictionary<string, string?> { ["term"] = term.Term, ["version"] = term.Version.ToString() }));
        await store.SaveChangesAsync(cancellationToken);
        return TrustMap.Term(term);
    }
}

public sealed record DeactivateProhibitedTermCommand(Guid Id) : ICommand<ProhibitedTermDto>;

internal sealed class DeactivateProhibitedTermHandler(ITrustStore store, ICurrentUser user, IAuditTrail audit, IClock clock)
    : ICommandHandler<DeactivateProhibitedTermCommand, ProhibitedTermDto>
{
    public async Task<Result<ProhibitedTermDto>> Handle(DeactivateProhibitedTermCommand request, CancellationToken cancellationToken)
    {
        var term = await store.GetTermAsync(request.Id, cancellationToken);
        if (term is null)
        {
            return TrustErrors.TermNotFound;
        }

        var now = clock.UtcNow;
        term.Deactivate(now);
        store.AddTermHistory(ProhibitedTermHistory.Record(term.Id, term.Version, "deactivated", user.UserId, TrustMap.TermSnapshotJson(term), now));
        audit.Record(new AuditChange(null, "prohibited_term", term.Id, "trust.term.deactivated", After: new Dictionary<string, string?> { ["term"] = term.Term }));
        await store.SaveChangesAsync(cancellationToken);
        return TrustMap.Term(term);
    }
}

public sealed record ListProhibitedTermHistoryQuery(Guid Id) : IQuery<IReadOnlyList<ProhibitedTermHistoryDto>>;

internal sealed class ListProhibitedTermHistoryHandler(ITrustStore store)
    : IQueryHandler<ListProhibitedTermHistoryQuery, IReadOnlyList<ProhibitedTermHistoryDto>>
{
    public async Task<Result<IReadOnlyList<ProhibitedTermHistoryDto>>> Handle(ListProhibitedTermHistoryQuery request, CancellationToken cancellationToken)
    {
        var term = await store.GetTermAsync(request.Id, cancellationToken);
        if (term is null)
        {
            return TrustErrors.TermNotFound;
        }

        var rows = await store.ListTermHistoryAsync(request.Id, cancellationToken);
        return rows.Select(h => new ProhibitedTermHistoryDto(h.Id, h.Version, h.Action, h.ActorAccountId, h.SnapshotJson, h.OccurredAt)).ToList();
    }
}

public sealed record ListSanctionsQuery(Guid? AccountId = null) : IQuery<IReadOnlyList<SanctionDto>>;

internal sealed class ListSanctionsHandler(ITrustStore store)
    : IQueryHandler<ListSanctionsQuery, IReadOnlyList<SanctionDto>>
{
    public async Task<Result<IReadOnlyList<SanctionDto>>> Handle(ListSanctionsQuery request, CancellationToken cancellationToken) =>
        (await store.ListSanctionsAsync(request.AccountId, activeOnly: false, cancellationToken)).Select(TrustMap.Sanction).ToList();
}

public sealed record ApplySanctionCommand(Guid AccountId, string Kind, string Reason, int? DurationDays = null) : ICommand<SanctionDto>;

internal sealed class ApplySanctionHandler(
    ITrustStore store,
    IAccountEnforcement enforcement,
    ICurrentUser user,
    IEventBus bus,
    IAuditTrail audit,
    IClock clock)
    : ICommandHandler<ApplySanctionCommand, SanctionDto>
{
    public async Task<Result<SanctionDto>> Handle(ApplySanctionCommand request, CancellationToken cancellationToken)
    {
        var kind = TrustMap.ParseSanctionKind(request.Kind);
        if (kind is null)
        {
            return TrustErrors.SanctionInvalid;
        }

        var snapshot = await enforcement.GetSnapshotAsync(request.AccountId, cancellationToken);
        if (snapshot is null)
        {
            return TrustErrors.AccountNotFound;
        }

        var now = clock.UtcNow;
        var expiresAt = kind == SanctionKind.Suspension
            ? now.AddDays(Math.Clamp(request.DurationDays ?? 7, 1, 365))
            : (DateTimeOffset?)null;

        if (kind == SanctionKind.Ban)
        {
            var banSanction = await BanAccountHelper.ApplyBanAsync(store, enforcement, request.AccountId, request.Reason, user.UserId, now, bus, audit, cancellationToken);
            if (banSanction.IsFailure)
            {
                return banSanction.Error;
            }

            await store.SaveChangesAsync(cancellationToken);
            return TrustMap.Sanction(banSanction.Value);
        }

        var created = AccountSanction.Create(request.AccountId, kind.Value, request.Reason, user.UserId, expiresAt, now);
        if (created.IsFailure)
        {
            return created.Error;
        }

        store.AddSanction(created.Value);
        if (kind == SanctionKind.Suspension)
        {
            await enforcement.BlockByTrustAsync(request.AccountId, request.Reason.Trim(), cancellationToken);
        }

        store.AddDecision(ModerationDecision.Record(
            null,
            "account",
            request.AccountId,
            user.UserId,
            $"sanction_{TrustMap.SanctionKindName(kind.Value)}",
            "account_sanction",
            request.Reason.Trim(),
            JsonSerializer.Serialize(new { kind = TrustMap.SanctionKindName(kind.Value), expiresAt }),
            now));
        bus.Publish(new AccountSanctionedIntegrationEvent(request.AccountId, TrustMap.SanctionKindName(kind.Value), request.Reason.Trim()));
        audit.Record(new AuditChange(null, "account", request.AccountId, $"trust.sanction.{TrustMap.SanctionKindName(kind.Value)}", After: new Dictionary<string, string?> { ["reason"] = request.Reason }));
        await store.SaveChangesAsync(cancellationToken);
        return TrustMap.Sanction(created.Value);
    }
}

internal static class BanAccountHelper
{
    public static async Task<Result<AccountSanction>> ApplyBanAsync(
        ITrustStore store,
        IAccountEnforcement enforcement,
        Guid accountId,
        string reason,
        Guid? actorId,
        DateTimeOffset now,
        IEventBus bus,
        IAuditTrail audit,
        CancellationToken cancellationToken)
    {
        var created = AccountSanction.Create(accountId, SanctionKind.Ban, reason, actorId, null, now);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var sanction = created.Value;
        store.AddSanction(sanction);

        var snapshot = await enforcement.GetSnapshotAsync(accountId, cancellationToken);
        if (snapshot is not null)
        {
            await AddIdentifierIfMissingAsync(store, sanction.Id, BanIdentifierKind.Phone, snapshot.Phone, now, cancellationToken);
            await AddIdentifierIfMissingAsync(store, sanction.Id, BanIdentifierKind.Cpf, snapshot.Cpf, now, cancellationToken);
            foreach (var device in snapshot.RecentDeviceIds)
            {
                await AddIdentifierIfMissingAsync(store, sanction.Id, BanIdentifierKind.Device, device, now, cancellationToken);
            }

            await enforcement.BlockByTrustAsync(accountId, reason.Trim(), cancellationToken);
        }

        store.AddDecision(ModerationDecision.Record(
            null,
            "account",
            accountId,
            actorId,
            "sanction_ban",
            "account_ban",
            reason.Trim(),
            JsonSerializer.Serialize(new { deviceCount = snapshot?.RecentDeviceIds.Count ?? 0, hasCpf = !string.IsNullOrEmpty(snapshot?.Cpf) }),
            now));
        bus.Publish(new AccountSanctionedIntegrationEvent(accountId, "ban", reason.Trim()));
        audit.Record(new AuditChange(null, "account", accountId, "trust.sanction.ban", After: new Dictionary<string, string?> { ["reason"] = reason }));
        return sanction;
    }

    private static async Task AddIdentifierIfMissingAsync(
        ITrustStore store,
        Guid sanctionId,
        BanIdentifierKind kind,
        string? rawValue,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return;
        }

        var hash = TrustTextNormalizer.HashIdentifier(kind, rawValue);
        if (!await store.IsBanHashPresentAsync(kind, hash, cancellationToken))
        {
            store.AddBanIdentifier(BanIdentifier.Create(sanctionId, kind, rawValue, now));
        }
    }
}

public sealed record ListRiskSignalsQuery(Guid? AccountId = null, int Limit = 50) : IQuery<IReadOnlyList<RiskSignalDto>>;

internal sealed class ListRiskSignalsHandler(ITrustStore store)
    : IQueryHandler<ListRiskSignalsQuery, IReadOnlyList<RiskSignalDto>>
{
    public async Task<Result<IReadOnlyList<RiskSignalDto>>> Handle(ListRiskSignalsQuery request, CancellationToken cancellationToken)
    {
        var items = await store.ListRiskSignalsAsync(request.AccountId, Math.Clamp(request.Limit, 1, 200), cancellationToken);
        return items.Select(r => new RiskSignalDto(r.Id, r.AccountId, r.Kind, r.Severity, r.DetailsJson, r.OccurredAt)).ToList();
    }
}
