namespace Mawi.Market.SharedKernel.Events;

/// <summary>
/// Evento publicado para outros módulos. Gravado no Outbox na mesma transação e entregue pelo menos
/// uma vez: consumidores devem ser idempotentes.
/// </summary>
public interface IIntegrationEvent
{
    Guid EventId { get; }

    DateTimeOffset OccurredAt { get; }

    /// <summary>Vendedor dono do recurso, quando houver. O processador do Outbox restaura esse contexto.</summary>
    Guid? SellerId { get; }
}

public abstract record IntegrationEvent(Guid? SellerId = null) : IIntegrationEvent
{
    public Guid EventId { get; init; } = Guid.CreateVersion7();

    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
}
