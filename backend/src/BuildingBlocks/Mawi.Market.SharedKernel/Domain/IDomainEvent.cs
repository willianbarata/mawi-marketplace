namespace Mawi.Market.SharedKernel.Domain;

/// <summary>Fato ocorrido dentro de um módulo, tratado na mesma transação.</summary>
public interface IDomainEvent
{
    Guid EventId { get; }

    DateTimeOffset OccurredAt { get; }
}

/// <summary>Base conveniente para eventos de domínio.</summary>
public abstract record DomainEvent : IDomainEvent
{
    public Guid EventId { get; init; } = Guid.CreateVersion7();

    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
}
