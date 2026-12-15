using Mawi.Market.SharedKernel.Events;

namespace Mawi.Market.Modules.Audit.Contracts;

public static class AuditModuleInfo
{
    public const string Code = "audit";
    public const string Schema = "audit";
}

public static class AuditPermissions
{
    /// <summary>Registros de acesso (IP, porta): só para ordem judicial e apuração (RN-AUD-04). Cada consulta é registrada.</summary>
    public const string Legal = "audit.legal";

    /// <summary>Trilha de ações por loja ou entidade (suporte, fraude).</summary>
    public const string Read = "audit.read";
}

/// <summary>
/// Mudança sensível para a trilha (RN-AUD-02). <paramref name="Before"/> e <paramref name="After"/> trazem só os campos
/// alterados, já mascarados quando sensíveis (ex.: chave Pix).
/// </summary>
public sealed record AuditChange(
    Guid? SellerId,
    string EntityType,
    Guid EntityId,
    string Action,
    IReadOnlyDictionary<string, string?>? Before = null,
    IReadOnlyDictionary<string, string?>? After = null);

/// <summary>
/// Trilha de auditoria. Chame <b>antes</b> de salvar: a entrada vai no Outbox do módulo, na mesma transação da mudança,
/// e o módulo audit a grava depois (imutável). Quem age vem do usuário da requisição; rotinas aparecem como "sistema".
/// </summary>
public interface IAuditTrail
{
    void Record(AuditChange change);
}

public sealed record AuditRecordedIntegrationEvent(
    Guid? SellerId,
    Guid? ActorId,
    string EntityType,
    Guid EntityId,
    string Action,
    IReadOnlyDictionary<string, string?>? Before,
    IReadOnlyDictionary<string, string?>? After) : IntegrationEvent(SellerId);
