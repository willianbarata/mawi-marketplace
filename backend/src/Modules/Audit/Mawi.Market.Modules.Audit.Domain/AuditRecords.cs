namespace Mawi.Market.Modules.Audit.Domain;

/// <summary>Registro de acesso (RN-AUD-01). Só inserção; apagado pela rotina de expiração depois de 6 meses.</summary>
public sealed class AccessLog
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(183);

    private AccessLog()
    {
    }

    public Guid Id { get; private set; }

    public Guid AccountId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public string? IpAddress { get; private set; }

    public int? Port { get; private set; }

    public string? DeviceId { get; private set; }

    public string? UserAgent { get; private set; }

    public string Action { get; private set; } = string.Empty;

    public static AccessLog Create(Guid accountId, DateTimeOffset occurredAt, string? ipAddress, int? port, string? deviceId, string? userAgent, string action) => new()
    {
        Id = Guid.CreateVersion7(),
        AccountId = accountId,
        OccurredAt = occurredAt,
        IpAddress = ipAddress,
        Port = port is > 0 ? port : null,
        DeviceId = Cut(deviceId, 100),
        UserAgent = Cut(userAgent, 300),
        Action = Cut(action, 300) ?? string.Empty,
    };

    /// <summary>Início do prazo legal: registros anteriores podem ser apagados (CA-AUD-02).</summary>
    public static DateTimeOffset RetentionCutoff(DateTimeOffset now) => now.AddMonths(-6);

    private static string? Cut(string? value, int max) => value is null ? null : value.Length <= max ? value : value[..max];
}

/// <summary>Entrada imutável da trilha de ações (RN-AUD-02, RN-AUD-03).</summary>
public sealed class AuditEntry
{
    private AuditEntry()
    {
    }

    public Guid Id { get; private set; }

    public Guid? SellerId { get; private set; }

    /// <summary>Quem agiu; nulo para rotinas do sistema.</summary>
    public Guid? ActorId { get; private set; }

    public string EntityType { get; private set; } = string.Empty;

    public Guid EntityId { get; private set; }

    public string Action { get; private set; } = string.Empty;

    /// <summary>jsonb com os campos alterados antes da mudança.</summary>
    public string? Before { get; private set; }

    public string? After { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public static AuditEntry Create(Guid id, Guid? sellerId, Guid? actorId, string entityType, Guid entityId, string action, string? before, string? after, DateTimeOffset occurredAt) => new()
    {
        Id = id,
        SellerId = sellerId,
        ActorId = actorId,
        EntityType = entityType,
        EntityId = entityId,
        Action = action,
        Before = before,
        After = after,
        OccurredAt = occurredAt,
    };
}
