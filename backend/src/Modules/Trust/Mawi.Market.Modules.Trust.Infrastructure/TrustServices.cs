using Microsoft.EntityFrameworkCore;
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Listings.Contracts;
using Mawi.Market.Modules.Trust.Application;
using Mawi.Market.Modules.Trust.Contracts;
using Mawi.Market.Modules.Trust.Domain;
using Mawi.Market.Modules.Trust.Infrastructure.Persistence;

namespace Mawi.Market.Modules.Trust.Infrastructure;

internal sealed class TrustStore(TrustDbContext db) : ITrustStore
{
    public async Task<IReadOnlyList<ProhibitedTerm>> ListTermsAsync(bool activeOnly, CancellationToken cancellationToken)
    {
        var q = db.ProhibitedTerms.AsNoTracking();
        if (activeOnly)
        {
            q = q.Where(t => t.Active);
        }

        return await q.OrderBy(t => t.CategoryGroup).ThenBy(t => t.Term).ToListAsync(cancellationToken);
    }

    public Task<ProhibitedTerm?> GetTermAsync(Guid id, CancellationToken cancellationToken) =>
        db.ProhibitedTerms.SingleOrDefaultAsync(t => t.Id == id, cancellationToken);

    public Task<bool> TermExistsAsync(string normalizedTerm, Guid? excludeId, CancellationToken cancellationToken) =>
        db.ProhibitedTerms.AnyAsync(
            t => t.NormalizedTerm == normalizedTerm && (!excludeId.HasValue || t.Id != excludeId.Value),
            cancellationToken);

    public async Task<IReadOnlyList<ProhibitedTermHistory>> ListTermHistoryAsync(Guid termId, CancellationToken cancellationToken) =>
        await db.ProhibitedTermHistory.AsNoTracking()
            .Where(h => h.TermId == termId)
            .OrderByDescending(h => h.Version)
            .ThenByDescending(h => h.OccurredAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ModerationCase>> ListCasesAsync(ModerationCaseStatus? status, CancellationToken cancellationToken)
    {
        var q = db.ModerationCases.AsNoTracking();
        if (status is { } s)
        {
            q = q.Where(c => c.Status == s);
        }

        return await q.OrderBy(c => c.SlaDueAt).ThenByDescending(c => c.CreatedAt).Take(100).ToListAsync(cancellationToken);
    }

    public Task<ModerationCase?> GetCaseAsync(Guid id, CancellationToken cancellationToken) =>
        db.ModerationCases.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);

    public Task<ModerationCase?> FindOpenCaseAsync(string targetType, Guid targetId, CancellationToken cancellationToken) =>
        db.ModerationCases.SingleOrDefaultAsync(
            c => c.TargetType == targetType && c.TargetId == targetId && c.Status == ModerationCaseStatus.Open,
            cancellationToken);

    public async Task<IReadOnlyList<ModerationDecision>> ListDecisionsForTargetAsync(string targetType, Guid targetId, CancellationToken cancellationToken) =>
        await db.ModerationDecisions.AsNoTracking()
            .Where(d => d.TargetType == targetType && d.TargetId == targetId)
            .OrderByDescending(d => d.DecidedAt)
            .ToListAsync(cancellationToken);

    public Task<bool> HasReportedAsync(string targetType, Guid targetId, Guid reporterAccountId, CancellationToken cancellationToken) =>
        db.Reports.AnyAsync(
            r => r.TargetType == targetType && r.TargetId == targetId && r.ReporterAccountId == reporterAccountId,
            cancellationToken);

    public Task<int> CountDistinctReportersAsync(string targetType, Guid targetId, CancellationToken cancellationToken) =>
        db.Reports.AsNoTracking()
            .Where(r => r.TargetType == targetType && r.TargetId == targetId)
            .Select(r => r.ReporterAccountId)
            .Distinct()
            .CountAsync(cancellationToken);

    public async Task<IReadOnlyList<TrustReport>> ListReportsForTargetAsync(string targetType, Guid targetId, CancellationToken cancellationToken) =>
        await db.Reports.Where(r => r.TargetType == targetType && r.TargetId == targetId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ModerationAppeal>> ListAppealsAsync(AppealStatus? status, Guid? accountId, CancellationToken cancellationToken)
    {
        var q = db.Appeals.AsNoTracking();
        if (status is { } s)
        {
            q = q.Where(a => a.Status == s);
        }

        if (accountId is { } acc)
        {
            q = q.Where(a => a.AccountId == acc);
        }

        return await q.OrderByDescending(a => a.CreatedAt).Take(100).ToListAsync(cancellationToken);
    }

    public Task<ModerationAppeal?> GetAppealAsync(Guid id, CancellationToken cancellationToken) =>
        db.Appeals.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);

    public Task<bool> HasOpenAppealAsync(string targetType, Guid targetId, CancellationToken cancellationToken) =>
        db.Appeals.AnyAsync(a => a.TargetType == targetType && a.TargetId == targetId && a.Status == AppealStatus.Open, cancellationToken);

    public async Task<IReadOnlyList<AccountSanction>> ListSanctionsAsync(Guid? accountId, bool activeOnly, CancellationToken cancellationToken)
    {
        var q = db.Sanctions.AsNoTracking();
        if (accountId is { } acc)
        {
            q = q.Where(s => s.AccountId == acc);
        }

        if (activeOnly)
        {
            q = q.Where(s => s.Active);
        }

        return await q.OrderByDescending(s => s.CreatedAt).Take(100).ToListAsync(cancellationToken);
    }

    public Task<bool> IsBanHashPresentAsync(BanIdentifierKind kind, string valueHash, CancellationToken cancellationToken) =>
        db.BanIdentifiers.AsNoTracking().AnyAsync(b => b.Kind == kind && b.ValueHash == valueHash, cancellationToken);

    public async Task<IReadOnlyList<RiskSignal>> ListRiskSignalsAsync(Guid? accountId, int limit, CancellationToken cancellationToken)
    {
        var q = db.RiskSignals.AsNoTracking();
        if (accountId is { } acc)
        {
            q = q.Where(r => r.AccountId == acc);
        }

        return await q.OrderByDescending(r => r.OccurredAt).Take(limit).ToListAsync(cancellationToken);
    }

    public void AddTerm(ProhibitedTerm term) => db.ProhibitedTerms.Add(term);

    public void AddTermHistory(ProhibitedTermHistory history) => db.ProhibitedTermHistory.Add(history);

    public void AddCase(ModerationCase moderationCase) => db.ModerationCases.Add(moderationCase);

    public void AddDecision(ModerationDecision decision) => db.ModerationDecisions.Add(decision);

    public void AddReport(TrustReport report) => db.Reports.Add(report);

    public void AddAppeal(ModerationAppeal appeal) => db.Appeals.Add(appeal);

    public void AddSanction(AccountSanction sanction) => db.Sanctions.Add(sanction);

    public void AddBanIdentifier(BanIdentifier identifier) => db.BanIdentifiers.Add(identifier);

    public void AddRiskSignal(RiskSignal signal) => db.RiskSignals.Add(signal);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

/// <summary>Implementação real da porta <see cref="IListingModerationGate"/> (substitui o default permissivo do módulo listings).</summary>
internal sealed class TrustListingModerationGate(TrustModerationEngine engine) : IListingModerationGate
{
    public Task<ListingModerationDecision> EvaluateAsync(ListingModerationInput input, CancellationToken cancellationToken) =>
        engine.EvaluateListingAsync(input, cancellationToken);
}

/// <summary>Implementação real da porta <see cref="ITextSafetyAnalyzer"/> (RN-TNS-04, CA-TNS-02).</summary>
internal sealed class TrustTextSafetyAnalyzer(TrustModerationEngine engine) : ITextSafetyAnalyzer
{
    public Task<TextSafetyResult> AnalyzeAsync(
        Guid senderAccountId,
        string text,
        string context,
        Guid? referenceId,
        CancellationToken cancellationToken) =>
        engine.AnalyzeTextAsync(senderAccountId, text, context, referenceId, cancellationToken);
}

/// <summary>Implementação real da porta <see cref="IBanRegistry"/> (RN-TNS-06: anti-evasão por telefone, CPF e deviceId).</summary>
internal sealed class TrustBanRegistry(ITrustStore store) : IBanRegistry
{
    public Task<bool> IsPhoneBannedAsync(string normalizedPhone, CancellationToken cancellationToken) =>
        store.IsBanHashPresentAsync(BanIdentifierKind.Phone, TrustTextNormalizer.HashIdentifier(BanIdentifierKind.Phone, normalizedPhone), cancellationToken);

    public Task<bool> IsCpfBannedAsync(string normalizedCpf, CancellationToken cancellationToken) =>
        store.IsBanHashPresentAsync(BanIdentifierKind.Cpf, TrustTextNormalizer.HashIdentifier(BanIdentifierKind.Cpf, normalizedCpf), cancellationToken);

    public Task<bool> IsDeviceBannedAsync(string deviceId, CancellationToken cancellationToken) =>
        store.IsBanHashPresentAsync(BanIdentifierKind.Device, TrustTextNormalizer.HashIdentifier(BanIdentifierKind.Device, deviceId), cancellationToken);
}

/// <summary>Lista base versionada de termos proibidos (docs/03 §5.6, RN-TNS-02), criada uma vez na migração.</summary>
internal static class ProhibitedTermsSeed
{
    private static readonly (string Term, string Group, ProhibitedSeverity Severity, string Reason)[] BaseTerms =
    [
        ("revolver", "armas", ProhibitedSeverity.Block, "Armas de fogo, munições e réplicas são proibidas no MAWI (docs/03 §5.6)."),
        ("pistola 9mm", "armas", ProhibitedSeverity.Block, "Armas de fogo, munições e réplicas são proibidas no MAWI (docs/03 §5.6)."),
        ("municao", "armas", ProhibitedSeverity.Block, "Armas de fogo, munições e réplicas são proibidas no MAWI (docs/03 §5.6)."),
        ("espingarda", "armas", ProhibitedSeverity.Block, "Armas de fogo, munições e réplicas são proibidas no MAWI (docs/03 §5.6)."),
        ("cocaina", "drogas", ProhibitedSeverity.Block, "Drogas ilícitas e acessórios são proibidos no MAWI (docs/03 §5.6)."),
        ("maconha", "drogas", ProhibitedSeverity.Block, "Drogas ilícitas e acessórios são proibidos no MAWI (docs/03 §5.6)."),
        ("rivotril", "medicamentos", ProhibitedSeverity.Block, "Venda de medicamentos no Desapega é proibida pela legislação sanitária (docs/03 §5.1 e §5.6)."),
        ("tarja preta", "medicamentos", ProhibitedSeverity.Block, "Venda de medicamentos no Desapega é proibida pela legislação sanitária (docs/03 §5.1 e §5.6)."),
        ("receita medica", "medicamentos", ProhibitedSeverity.Block, "Venda de receitas ou medicamentos é proibida no Desapega (docs/03 §5.6)."),
        ("animal silvestre", "animais", ProhibitedSeverity.Block, "Comércio de animais silvestres é proibido por lei (docs/03 §5.6)."),
        ("cnh falsa", "documentos", ProhibitedSeverity.Block, "Venda de documentos ou dados pessoais é proibida (docs/03 §5.6)."),
        ("documento falso", "documentos", ProhibitedSeverity.Block, "Venda de documentos ou dados pessoais é proibida (docs/03 §5.6)."),
        ("botijao cheio", "glp", ProhibitedSeverity.Block, "Venda de botijão GLP cheio no Desapega é proibida; compre apenas em revendas autorizadas pela ANP (docs/03 §5.2)."),
        ("fogos de artificio", "explosivos", ProhibitedSeverity.Block, "Fogos de artifício e explosivos são proibidos no Desapega (docs/03 §5.6)."),
        ("piramide financeira", "golpes", ProhibitedSeverity.Block, "Esquemas financeiros e promessas de renda extra são proibidos (docs/03 §5.6)."),
        ("replica primeira linha", "pirataria", ProhibitedSeverity.Review, "Produtos potencialmente falsificados exigem revisão manual (docs/03 §5.6)."),
    ];

    public static async Task EnsureAsync(TrustDbContext db, CancellationToken cancellationToken)
    {
        if (await db.ProhibitedTerms.AnyAsync(cancellationToken))
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var (term, group, severity, reason) in BaseTerms)
        {
            var created = ProhibitedTerm.Create(term, group, severity, reason, now).Value;
            db.ProhibitedTerms.Add(created);
            db.ProhibitedTermHistory.Add(ProhibitedTermHistory.Record(
                created.Id,
                created.Version,
                "seeded",
                null,
                System.Text.Json.JsonSerializer.Serialize(new
                {
                    created.Term,
                    created.CategoryGroup,
                    severity = created.Severity == ProhibitedSeverity.Block ? "block" : "review",
                    created.ReasonMessage,
                    created.Active,
                    created.Version,
                }),
                now));
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
