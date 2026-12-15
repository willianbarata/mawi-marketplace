namespace Mawi.Market.Infrastructure.Outbox;

/// <summary>
/// Evento de integração gravado na mesma transação do agregado e entregue depois pelo Worker.
/// Tabela de infraestrutura (o processador restaura o vendedor da mensagem, quando houver,
/// antes de chamar os handlers).
/// </summary>
public sealed class OutboxMessage
{
    public Guid Id { get; set; }

    public Guid? SellerId { get; set; }

    /// <summary>"Namespace.Tipo, Assembly".</summary>
    public string Type { get; set; } = string.Empty;

    public string Payload { get; set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; set; }

    public DateTimeOffset? ProcessedAt { get; set; }

    public int Attempts { get; set; }

    public string? LastError { get; set; }

    public DateTimeOffset? NextAttemptAt { get; set; }
}

/// <summary>Registro de que um handler já processou uma mensagem (idempotência em reentregas).</summary>
public sealed class OutboxConsumer
{
    public Guid MessageId { get; set; }

    public string Handler { get; set; } = string.Empty;

    public DateTimeOffset ProcessedAt { get; set; }
}
