using System.Collections.Concurrent;

namespace Mawi.Market.Infrastructure.Outbox;

/// <summary>Acorda o OutboxProcessor assim que novas mensagens são gravadas, evitando esperar o intervalo de polling.</summary>
public sealed class OutboxNotifier
{
    private readonly ConcurrentDictionary<Type, SemaphoreSlim> _signals = new();

    public void Notify(Type contextType)
    {
        var sem = _signals.GetOrAdd(contextType, static _ => new SemaphoreSlim(0, 1));
        if (sem.CurrentCount == 0)
        {
            try
            {
                sem.Release();
            }
            catch (SemaphoreFullException)
            {
                // Já sinalizado por outra thread.
            }
        }
    }

    public Task WaitAsync(Type contextType, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var sem = _signals.GetOrAdd(contextType, static _ => new SemaphoreSlim(0, 1));
        return sem.WaitAsync(timeout, cancellationToken);
    }
}
