using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Events;

namespace Mawi.Market.Application.Events;

/// <summary>Handler de evento de domínio, executado na mesma transação do agregado.</summary>
public interface IDomainEventHandler<in TEvent>
    where TEvent : IDomainEvent
{
    Task Handle(TEvent domainEvent, CancellationToken cancellationToken);
}

/// <summary>Handler de evento de integração vindo de outro módulo (via Outbox). Deve ser idempotente.</summary>
public interface IIntegrationEventHandler<in TEvent>
    where TEvent : IIntegrationEvent
{
    Task Handle(TEvent integrationEvent, CancellationToken cancellationToken);
}

/// <summary>Publica eventos de integração no Outbox da transação atual.</summary>
public interface IEventBus
{
    void Publish(IIntegrationEvent integrationEvent);
}
