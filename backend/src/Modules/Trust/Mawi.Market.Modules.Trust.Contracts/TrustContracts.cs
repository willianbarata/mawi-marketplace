using Mawi.Market.SharedKernel.Events;

namespace Mawi.Market.Modules.Trust.Contracts;

public static class TrustModuleInfo
{
    public const string Code = "trust";
    public const string Schema = "trust";
}

public static class TrustPermissions
{
    public const string Moderate = "trust.moderate";
    public const string Manage = "trust.manage";
}

public sealed record TextSafetyAlert(string Code, string Severity, string Message);

public sealed record TextSafetyResult(bool Allowed, IReadOnlyList<TextSafetyAlert> Alerts);

/// <summary>
/// Analisador de segurança em texto (RN-TNS-04, CA-TNS-02): nunca bloqueia a mensagem, mas retorna alertas
/// para o destinatário e grava sinal de risco para o remetente. Consumido também pelo módulo <c>chat</c> (Etapa 20).
/// </summary>
public interface ITextSafetyAnalyzer
{
    Task<TextSafetyResult> AnalyzeAsync(
        Guid senderAccountId,
        string text,
        string context,
        Guid? referenceId,
        CancellationToken cancellationToken);
}

public sealed record ModerationCaseOpenedIntegrationEvent(
    Guid CaseId,
    string TargetType,
    Guid TargetId,
    string RuleCode,
    string Priority) : IntegrationEvent;

public sealed record ListingModerationDecidedIntegrationEvent(
    Guid ListingId,
    Guid OwnerAccountId,
    string Action,
    string Reason) : IntegrationEvent;

public sealed record AccountSanctionedIntegrationEvent(
    Guid AccountId,
    string Kind,
    string Reason) : IntegrationEvent;
