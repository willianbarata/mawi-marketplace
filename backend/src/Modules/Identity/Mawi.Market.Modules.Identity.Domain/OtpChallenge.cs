using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Identity.Domain;

public readonly record struct OtpChallengeId(Guid Value)
{
    public static OtpChallengeId New() => new(Ids.New());
}

public enum OtpChannel
{
    WhatsApp = 0,
    Sms = 1,
}

public sealed record OtpLockedOut(string Phone, string? IpAddress) : DomainEvent;

/// <summary>
/// Código de uso único enviado ao telefone (RN-IDN-02): 6 dígitos, 5 minutos, até 5 tentativas.
/// Errar a 5ª vez trava o telefone por 15 minutos (CA-IDN-02). Só o hash do código é guardado.
/// </summary>
public sealed class OtpChallenge : AggregateRoot<OtpChallengeId>
{
    public const int CodeLength = 6;
    public const int MaxAttempts = 5;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    private OtpChallenge()
    {
    }

    private OtpChallenge(OtpChallengeId id, string phone, string codeHash, OtpChannel channel, string? ipAddress, DateTimeOffset now)
        : base(id)
    {
        Phone = phone;
        CodeHash = codeHash;
        Channel = channel;
        IpAddress = ipAddress;
        IssuedAt = now;
        ExpiresAt = now.Add(Lifetime);
    }

    public string Phone { get; private set; } = string.Empty;

    public string CodeHash { get; private set; } = string.Empty;

    public OtpChannel Channel { get; private set; }

    public string? IpAddress { get; private set; }

    public DateTimeOffset IssuedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public int FailedAttempts { get; private set; }

    public DateTimeOffset? ConsumedAt { get; private set; }

    /// <summary>Preenchido quando as tentativas acabam: o telefone fica travado até esta data.</summary>
    public DateTimeOffset? LockedUntil { get; private set; }

    public static OtpChallenge Issue(string phone, string codeHash, OtpChannel channel, string? ipAddress, DateTimeOffset now) =>
        new(OtpChallengeId.New(), phone, codeHash, channel, ipAddress, now);

    public bool IsLocked(DateTimeOffset now) => LockedUntil is { } until && until > now;

    /// <summary>Confere o código. O chamador compara os hashes (tempo constante) e informa se bateu.</summary>
    public Result Verify(bool codeMatches, DateTimeOffset now)
    {
        if (IsLocked(now) || FailedAttempts >= MaxAttempts)
        {
            return IdentityErrors.OtpLocked;
        }

        if (ConsumedAt is not null || now >= ExpiresAt)
        {
            return IdentityErrors.OtpExpired;
        }

        if (codeMatches)
        {
            ConsumedAt = now;
            return Result.Success();
        }

        FailedAttempts++;
        if (FailedAttempts >= MaxAttempts)
        {
            LockedUntil = now.Add(LockDuration);
            Raise(new OtpLockedOut(Phone, IpAddress));
            return IdentityErrors.OtpLocked;
        }

        return IdentityErrors.OtpInvalid;
    }
}
