using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Identity.Domain;

public readonly record struct SessionId(Guid Value)
{
    public static SessionId New() => new(Ids.New());

    public override string ToString() => Value.ToString();
}

/// <summary>
/// Sessão de um aparelho num app (RN-IDN-05): o token de renovação é rotativo e só o hash fica no banco.
/// Apresentar um token antigo (já trocado) indica vazamento: a sessão é revogada.
/// </summary>
public sealed class Session : AggregateRoot<SessionId>
{
    public const int DeviceNameMaxLength = 80;
    public static readonly TimeSpan RefreshLifetime = TimeSpan.FromDays(30);

    private Session()
    {
    }

    private Session(SessionId id, AccountId accountId, string app, string deviceId, string? deviceName, string? platform, string? ipAddress, string refreshTokenHash, DateTimeOffset now)
        : base(id)
    {
        AccountId = accountId;
        App = app;
        DeviceId = deviceId;
        DeviceName = deviceName;
        Platform = platform;
        IpAddress = ipAddress;
        RefreshTokenHash = refreshTokenHash;
        StartedAt = now;
        LastSeenAt = now;
        ExpiresAt = now.Add(RefreshLifetime);
    }

    public AccountId AccountId { get; private set; }

    public string App { get; private set; } = string.Empty;

    public string DeviceId { get; private set; } = string.Empty;

    public string? DeviceName { get; private set; }

    public string? Platform { get; private set; }

    public string? IpAddress { get; private set; }

    public string RefreshTokenHash { get; private set; } = string.Empty;

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset LastSeenAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && now < ExpiresAt;

    public static Session Start(AccountId accountId, string app, string deviceId, string? deviceName, string? platform, string? ipAddress, string refreshTokenHash, DateTimeOffset now)
    {
        deviceName = string.IsNullOrWhiteSpace(deviceName) ? null : deviceName.Trim()[..Math.Min(deviceName.Trim().Length, DeviceNameMaxLength)];
        return new Session(SessionId.New(), accountId, app, deviceId.Trim(), deviceName, platform, ipAddress, refreshTokenHash, now);
    }

    /// <summary>Troca o token de renovação. Token diferente do atual = reuso: revoga a sessão.</summary>
    public Result Rotate(bool tokenMatches, string app, string newRefreshTokenHash, string? ipAddress, DateTimeOffset now)
    {
        if (!IsActive(now))
        {
            return IdentityErrors.SessionInvalid;
        }

        if (!tokenMatches)
        {
            Revoke(now);
            return IdentityErrors.SessionInvalid;
        }

        if (!string.Equals(app, App, StringComparison.Ordinal))
        {
            return IdentityErrors.SessionInvalid;
        }

        RefreshTokenHash = newRefreshTokenHash;
        LastSeenAt = now;
        IpAddress = ipAddress;
        ExpiresAt = now.Add(RefreshLifetime);
        return Result.Success();
    }

    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;
}
