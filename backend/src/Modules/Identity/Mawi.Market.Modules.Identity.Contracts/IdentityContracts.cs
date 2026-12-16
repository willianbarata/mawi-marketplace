using Mawi.Market.SharedKernel.Events;

namespace Mawi.Market.Modules.Identity.Contracts;

public static class IdentityModuleInfo
{
    public const string Code = "identity";
    public const string Schema = "identity";
}

/// <summary>Apps que abrem sessão. Cada sessão vale só para o app em que o código foi confirmado (CA-IDN-06).</summary>
public static class ClientApps
{
    public const string Consumer = "consumer";
    public const string Partner = "partner";
    public const string Courier = "courier";
    public const string Backoffice = "backoffice";

    public static readonly IReadOnlyCollection<string> All = [Consumer, Partner, Courier, Backoffice];
}

public static class IdentityPermissions
{
    public const string Block = "identity.block";
}

public sealed record AccountCreatedIntegrationEvent(Guid AccountId) : IntegrationEvent;

public sealed record AccountDeletedIntegrationEvent(Guid AccountId) : IntegrationEvent;

public sealed record AccountBlockedIntegrationEvent(Guid AccountId, string Reason) : IntegrationEvent;

/// <summary>Sessão encerrada (logout, revogação de aparelho ou bloqueio): apaga token de push do aparelho (SPEC-RT-001 RN-RT-07).</summary>
public sealed record SessionRevokedIntegrationEvent(Guid AccountId, Guid SessionId, string DeviceId) : IntegrationEvent;

/// <summary>Muitas tentativas erradas de código: sinal para o antifraude (CA-IDN-02).</summary>
public sealed record OtpLockedOutIntegrationEvent(string MaskedPhone, string? IpAddress) : IntegrationEvent;

/// <summary>CPF já usado por outra conta: abre verificação manual (RN-IDN-01, CA-IDN-07).</summary>
public sealed record CpfConflictIntegrationEvent(Guid AccountId, Guid ExistingAccountId) : IntegrationEvent;

/// <summary>Dados mínimos de uma conta para outros módulos (ex.: equipe da loja). Sem CPF, e-mail nem data de nascimento.</summary>
public sealed record AccountSummary(Guid AccountId, string? Name, string? MaskedPhone);

/// <summary>Consultas de conta que outros módulos podem fazer (implementada pelo módulo identity).</summary>
public interface IAccountDirectory
{
    /// <summary>Telefone (E.164 sem "+") da conta ativa, ou nulo.</summary>
    Task<string?> GetPhoneAsync(Guid accountId, CancellationToken cancellationToken);

    /// <summary>Data de nascimento declarada (idade mínima de categoria, RN-ORD-09), ou nulo.</summary>
    Task<DateOnly?> GetBirthDateAsync(Guid accountId, CancellationToken cancellationToken);

    Task<IReadOnlyList<AccountSummary>> GetSummariesAsync(IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken);

    /// <summary>Conta do telefone (E.164 sem "+"), inclusive bloqueada ou excluída: usado em apuração legal (SPEC-AUD-001).</summary>
    Task<Guid?> FindByPhoneAsync(string phone, CancellationToken cancellationToken);

    /// <summary>Conta ativa possui CPF válido cadastrado (nível V1 transitório do Desapega, SPEC-CLS-001).</summary>
    Task<bool> HasValidCpfAsync(Guid accountId, CancellationToken cancellationToken);
}

/// <summary>
/// Consulta de bloqueio de re-cadastro para contas banidas (RN-TNS-06, SPEC-TNS-001).
/// Implementação padrão em <c>identity</c> é permissiva; o módulo <c>trust</c> substitui com hashes SHA-256 de banidos.
/// </summary>
public interface IBanRegistry
{
    Task<bool> IsPhoneBannedAsync(string normalizedPhone, CancellationToken cancellationToken);

    Task<bool> IsCpfBannedAsync(string normalizedCpf, CancellationToken cancellationToken);

    Task<bool> IsDeviceBannedAsync(string deviceId, CancellationToken cancellationToken);
}

/// <summary>Snapshot restrito para execução de banimento/sanção pelo módulo <c>trust</c> (nunca exposto a clientes).</summary>
public sealed record AccountEnforcementSnapshot(
    Guid AccountId,
    string? Phone,
    string? Cpf,
    IReadOnlyList<string> RecentDeviceIds);

/// <summary>Execução de bloqueio/desbloqueio de conta acionada pelo módulo <c>trust</c> (RN-TNS-06).</summary>
public interface IAccountEnforcement
{
    Task<AccountEnforcementSnapshot?> GetSnapshotAsync(Guid accountId, CancellationToken cancellationToken);

    Task<bool> BlockByTrustAsync(Guid accountId, string reason, CancellationToken cancellationToken);

    Task<bool> UnblockByTrustAsync(Guid accountId, CancellationToken cancellationToken);
}
