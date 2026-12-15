using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Notifications.Domain;

public static class NotificationErrors
{
    public static readonly Error InvalidDeviceId = Error.Validation("notifications.invalid_device_id", "Identificador do aparelho inválido.");
    public static readonly Error InvalidPlatform = Error.Validation("notifications.invalid_platform", "Plataforma inválida. Informe ios, android ou web.");
    public static readonly Error InvalidToken = Error.Validation("notifications.invalid_token", "Token de notificação inválido.");
    public static readonly Error InvalidType = Error.Validation("notifications.invalid_type", "Tipo de notificação desconhecido.");
    public static readonly Error CannotDisableOrderPlaced = Error.Validation("notifications.order_placed_required", "Avisos de pedido novo não podem ser desligados.");
}

/// <summary>Token de push vinculado à conta e ao aparelho (SPEC-RT-001 RN-RT-07). Sem seller_id.</summary>
public sealed class DeviceToken : AggregateRoot<Guid>
{
    private static readonly string[] ValidPlatforms = ["ios", "android", "web"];

    private DeviceToken()
    {
    }

    private DeviceToken(Guid id)
        : base(id)
    {
    }

    public Guid AccountId { get; private set; }

    public string DeviceId { get; private set; } = string.Empty;

    public string Platform { get; private set; } = string.Empty;

    public string Token { get; private set; } = string.Empty;

    public DateTimeOffset LastSeenAt { get; private set; }

    public static Result<DeviceToken> Register(Guid accountId, string deviceId, string platform, string token, DateTimeOffset now)
    {
        var validated = Validate(deviceId, platform, token);
        if (validated.IsFailure)
        {
            return validated.Error;
        }

        var (cleanDevice, cleanPlatform, cleanToken) = validated.Value;
        return new DeviceToken(Ids.New())
        {
            AccountId = accountId,
            DeviceId = cleanDevice,
            Platform = cleanPlatform,
            Token = cleanToken,
            LastSeenAt = now,
        };
    }

    public Result Refresh(string platform, string token, DateTimeOffset now)
    {
        var validated = Validate(DeviceId, platform, token);
        if (validated.IsFailure)
        {
            return validated.Error;
        }

        Platform = validated.Value.Platform;
        Token = validated.Value.Token;
        LastSeenAt = now;
        return Result.Success();
    }

    private static Result<(string DeviceId, string Platform, string Token)> Validate(string deviceId, string platform, string token)
    {
        var d = deviceId?.Trim() ?? string.Empty;
        if (d.Length is 0 or > 100)
        {
            return NotificationErrors.InvalidDeviceId;
        }

        var p = platform?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!ValidPlatforms.Contains(p))
        {
            return NotificationErrors.InvalidPlatform;
        }

        var t = token?.Trim() ?? string.Empty;
        if (t.Length is < 10 or > 300)
        {
            return NotificationErrors.InvalidToken;
        }

        return (d, p, t);
    }
}

/// <summary>Preferência de push por tipo transacional (RN-RT-04).</summary>
public sealed class NotificationPreference : AggregateRoot<Guid>
{
    private NotificationPreference()
    {
    }

    private NotificationPreference(Guid id)
        : base(id)
    {
    }

    public Guid AccountId { get; private set; }

    public string Type { get; private set; } = string.Empty;

    public bool Enabled { get; private set; }

    public static NotificationPreference Create(Guid accountId, string type, bool enabled) => new(Ids.New())
    {
        AccountId = accountId,
        Type = type,
        Enabled = enabled,
    };

    public void SetEnabled(bool enabled) => Enabled = enabled;
}
