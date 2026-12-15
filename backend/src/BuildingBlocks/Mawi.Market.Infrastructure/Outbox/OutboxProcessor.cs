using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.SharedKernel.Events;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Infrastructure.Outbox;

/// <summary>
/// Lê o Outbox de um módulo e entrega cada evento aos handlers de integração (de qualquer módulo),
/// restaurando o vendedor da mensagem. Entrega "pelo menos uma vez" com repetição exponencial;
/// <see cref="OutboxConsumer"/> evita reprocessar handlers que já tiveram sucesso.
/// </summary>
public sealed class OutboxProcessor<TContext>(
    IServiceScopeFactory scopeFactory,
    OutboxNotifier notifier,
    ILogger<OutboxProcessor<TContext>> logger) : BackgroundService
    where TContext : ModuleDbContext
{
    public const int BatchSize = 50;
    public const int MaxAttempts = 10;
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var processed = await ProcessBatchAsync(scopeFactory, logger, stoppingToken);
                if (processed == 0)
                {
                    await notifier.WaitAsync(typeof(TContext), Interval, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Falha no processamento do outbox de {Context}", typeof(TContext).Name);
                await Task.Delay(Interval, stoppingToken);
            }
        }
    }

    /// <summary>Processa um lote. Público para uso em testes de integração.</summary>
    public static async Task<int> ProcessBatchAsync(IServiceScopeFactory scopeFactory, ILogger logger, CancellationToken cancellationToken)
    {
        List<OutboxMessage> messages;
        DateTimeOffset now;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TContext>();
            now = scope.ServiceProvider.GetRequiredService<IClock>().UtcNow;
            messages = await db.OutboxMessages
                .AsNoTracking()
                .Where(m => m.ProcessedAt == null && m.Attempts < MaxAttempts && (m.NextAttemptAt == null || m.NextAttemptAt <= now))
                .OrderBy(m => m.OccurredAt)
                .Take(BatchSize)
                .ToListAsync(cancellationToken);
        }

        foreach (var message in messages)
        {
            await ProcessMessageAsync(scopeFactory, logger, message, now, cancellationToken);
        }

        return messages.Count;
    }

    private static async Task ProcessMessageAsync(
        IServiceScopeFactory scopeFactory,
        ILogger logger,
        OutboxMessage message,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var services = scope.ServiceProvider;
        if (message.SellerId is { } sellerId)
        {
            services.GetRequiredService<ISellerContextSetter>().SetSeller(sellerId);
        }

        var db = services.GetRequiredService<TContext>();
        var tracked = await db.OutboxMessages.SingleAsync(m => m.Id == message.Id, cancellationToken);

        try
        {
            var integrationEvent = EventSerializer.Deserialize(message.Type, message.Payload)
                ?? throw new InvalidOperationException($"Tipo de evento desconhecido: {message.Type}");

            var handlerType = typeof(IIntegrationEventHandler<>).MakeGenericType(integrationEvent.GetType());
            var done = await db.OutboxConsumers
                .Where(c => c.MessageId == message.Id)
                .Select(c => c.Handler)
                .ToListAsync(cancellationToken);

            foreach (var handler in services.GetServices(handlerType).OfType<object>())
            {
                var name = handler.GetType().FullName!;
                if (done.Contains(name))
                {
                    continue;
                }

                var method = handlerType.GetMethod(nameof(IIntegrationEventHandler<IIntegrationEvent>.Handle))!;
                await (Task)method.Invoke(handler, [integrationEvent, cancellationToken])!;
                db.OutboxConsumers.Add(new OutboxConsumer { MessageId = message.Id, Handler = name, ProcessedAt = now });
                await db.SaveChangesAsync(cancellationToken);
            }

            tracked.ProcessedAt = now;
            tracked.LastError = null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var error = ex is System.Reflection.TargetInvocationException { InnerException: { } inner } ? inner : ex;

            // O handler pode ter deixado alterações inválidas no contexto (a causa da falha): descarta tudo e
            // registra só a tentativa. Sem isso o SaveChanges abaixo repete o erro e a mensagem nunca avança.
            db.ChangeTracker.Clear();
            tracked = await db.OutboxMessages.SingleAsync(m => m.Id == message.Id, cancellationToken);
            tracked.Attempts++;
            tracked.LastError = error.Message.Length > 2000 ? error.Message[..2000] : error.Message;
            tracked.NextAttemptAt = now.AddSeconds(Math.Pow(2, tracked.Attempts));
            logger.LogWarning(error, "Evento {EventId} ({Type}) falhou na tentativa {Attempt}", message.Id, message.Type, tracked.Attempts);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
