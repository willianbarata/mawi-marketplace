using Mawi.Market.Application.Events;
using Mawi.Market.SharedKernel.Events;

namespace Mawi.Market.Infrastructure.Outbox;

/// <summary>
/// Coleta eventos de integração publicados durante o escopo. O <c>ModuleDbContext</c>
/// que salvar em seguida grava esses eventos no seu Outbox, na mesma transação.
/// </summary>
public sealed class EventBus : IEventBus
{
    private readonly List<IIntegrationEvent> _pending = [];

    public void Publish(IIntegrationEvent integrationEvent)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        _pending.Add(integrationEvent);
    }

    internal IReadOnlyList<IIntegrationEvent> Drain()
    {
        var events = _pending.ToArray();
        _pending.Clear();
        return events;
    }
}
