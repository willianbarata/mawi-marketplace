using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Identity.Domain;

public static class IdentityErrors
{
    public static readonly Error InvalidPhone = Error.Validation("identity.phone_invalid", "Informe um celular válido com DDD.");
    public static readonly Error InvalidApp = Error.Validation("identity.app_invalid", "Aplicativo desconhecido.");
    public static readonly Error OtpRateLimited = Error.TooManyRequests("identity.otp_rate_limited", "Muitos códigos pedidos. Aguarde um pouco e tente de novo.");
    public static readonly Error OtpInvalid = Error.Validation("identity.otp_invalid", "Código incorreto.");
    public static readonly Error OtpExpired = Error.Validation("identity.otp_expired", "O código expirou. Peça um novo.");
    public static readonly Error OtpLocked = Error.TooManyRequests("identity.otp_locked", "Muitas tentativas erradas. Tente de novo em 15 minutos.");
    public static readonly Error LoginUnavailable = Error.Forbidden("identity.login_unavailable", "Não foi possível entrar. Fale com o suporte.");
    public static readonly Error AccountBanned = Error.Forbidden("identity.account_banned", "Esta conta, documento ou aparelho está bloqueado pelas regras de segurança do MAWI (RN-TNS-06).");
    public static readonly Error SessionInvalid = Error.Unauthorized("identity.session_invalid", "Sua sessão terminou. Entre de novo.");
    public static readonly Error SessionNotFound = Error.NotFound("identity.session_not_found", "Sessão não encontrada.");
    public static readonly Error AccountNotFound = Error.NotFound("identity.account_not_found", "Conta não encontrada.");
    public static readonly Error InvalidName = Error.Validation("identity.name_invalid", $"Use até {Account.NameMaxLength} caracteres no nome.");
    public static readonly Error InvalidEmail = Error.Validation("identity.email_invalid", "Informe um e-mail válido.");
    public static readonly Error InvalidBirthDate = Error.Validation("identity.birth_date_invalid", "Data de nascimento inválida.");
    public static readonly Error InvalidCpf = Error.Validation("identity.cpf_invalid", "CPF inválido.");
    public static readonly Error CpfInUse = Error.Conflict("identity.cpf_in_use", "Este CPF já está em outra conta. Vamos verificar e entrar em contato.");

    /// <summary>Tempo de espera para pedir outro código, quando estourou o limite.</summary>
    public static Error OtpRateLimitedFor(TimeSpan wait) =>
        OtpRateLimited with { Message = $"Muitos códigos pedidos. Tente de novo em {Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes))} min." };
}

public interface IAccountRepository
{
    Task<Account?> GetAsync(AccountId id, CancellationToken cancellationToken);

    Task<Account?> FindByPhoneAsync(string phone, CancellationToken cancellationToken);

    Task<AccountId?> FindIdByCpfAsync(string cpf, CancellationToken cancellationToken);

    void Add(Account account);
}

public interface IOtpChallengeRepository
{
    Task<OtpChallenge?> GetLatestOpenAsync(string phone, DateTimeOffset now, CancellationToken cancellationToken);

    Task<DateTimeOffset?> LockedUntilAsync(string phone, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Datas de emissão dos códigos desde <paramref name="since"/> (para os limites de envio).</summary>
    Task<IReadOnlyList<DateTimeOffset>> IssuedForPhoneSinceAsync(string phone, DateTimeOffset since, CancellationToken cancellationToken);

    Task<int> CountForIpSinceAsync(string ipAddress, DateTimeOffset since, CancellationToken cancellationToken);

    void Add(OtpChallenge challenge);
}

public interface ISessionRepository
{
    Task<Session?> GetAsync(SessionId id, CancellationToken cancellationToken);

    Task<IReadOnlyList<Session>> ListActiveAsync(AccountId accountId, DateTimeOffset now, CancellationToken cancellationToken);

    void Add(Session session);
}

/// <summary>Grava as alterações dos três repositórios (mesma transação).</summary>
public interface IIdentityUnitOfWork
{
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
