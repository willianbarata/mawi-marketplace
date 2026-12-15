using System.Globalization;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Audit.Domain;
using Mawi.Market.Modules.Audit.Infrastructure.Persistence;
using Mawi.Market.SharedKernel.Time;
using Mawi.Market.Web.Auth;

namespace Mawi.Market.Modules.Audit.Infrastructure;

/// <summary>Publica a mudança no Outbox do módulo que vai salvar (mesma transação da mudança).</summary>
internal sealed class AuditTrail(IEventBus bus, ICurrentUser user) : IAuditTrail
{
    public void Record(AuditChange change) =>
        bus.Publish(new AuditRecordedIntegrationEvent(change.SellerId, user.UserId, change.EntityType, change.EntityId, change.Action, change.Before, change.After));
}

/// <summary>
/// Fila em memória dos registros de acesso (RN-AUD-01). Captura IP e porta já resolvidos pelos cabeçalhos de proxy
/// confiáveis (CA-AUD-05) e grava em lote, fora do caminho da resposta.
/// </summary>
public sealed class AccessLogBuffer(IHttpContextAccessor accessor, IClock clock, IServiceScopeFactory scopes) : IAccessLog
{
    private const int BatchSize = 500;
    private readonly Channel<AccessLog> _queue = Channel.CreateUnbounded<AccessLog>(new UnboundedChannelOptions { SingleReader = false });
    private readonly SemaphoreSlim _writing = new(1, 1);

    public void Record(Guid accountId, string action, string? deviceId = null)
    {
        var http = accessor.HttpContext;
        var connection = http?.Connection;
        _queue.Writer.TryWrite(AccessLog.Create(
            accountId,
            clock.UtcNow,
            connection?.RemoteIpAddress?.ToString(),
            connection?.RemotePort,
            deviceId ?? http?.User.FindFirst(MawiClaims.DeviceId)?.Value,
            http?.Request.Headers.UserAgent.ToString() is { Length: > 0 } agent ? agent : null,
            action));
    }

    /// <summary>Grava tudo o que está na fila. Público para os testes: depois dele, os registros já estão no banco.</summary>
    public async Task<int> FlushAsync(CancellationToken cancellationToken)
    {
        await _writing.WaitAsync(cancellationToken);
        try
        {
            var written = 0;
            var batch = new List<AccessLog>(BatchSize);
            while (true)
            {
                batch.Clear();
                while (batch.Count < BatchSize && _queue.Reader.TryRead(out var log))
                {
                    batch.Add(log);
                }

                if (batch.Count == 0)
                {
                    return written;
                }

                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AuditDbContext>();
                db.AccessLogs.AddRange(batch);
                await db.SaveChangesAsync(cancellationToken);
                written += batch.Count;
            }
        }
        finally
        {
            _writing.Release();
        }
    }

    internal ValueTask<bool> WaitToReadAsync(CancellationToken cancellationToken) => _queue.Reader.WaitToReadAsync(cancellationToken);
}

/// <summary>Grava os registros de acesso a cada segundo (ou assim que chegam, se a gravação anterior terminou).</summary>
internal sealed class AccessLogWriter(AccessLogBuffer buffer, ILogger<AccessLogWriter> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await buffer.WaitToReadAsync(stoppingToken);
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                await buffer.FlushAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Os registros do lote que falhou se perdem; o erro precisa aparecer no monitoramento (§6.8).
                logger.LogError(ex, "Falha ao gravar registros de acesso");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }

        await buffer.FlushAsync(CancellationToken.None);
    }
}

/// <summary>
/// Partições mensais de <c>access_logs</c> e expiração de 6 meses (RN-AUD-01, CA-AUD-02): derruba as partições
/// inteiras fora do prazo e apaga o resto antigo (partição da borda e a padrão) com a trava de exclusão liberada.
/// </summary>
public sealed class AccessLogRetention(AuditDbContext db, ILogger<AccessLogRetention> logger)
{
    private const string Prefix = "access_logs_y";

    public static string PartitionName(DateTimeOffset month) => $"{Prefix}{month.Year:D4}m{month.Month:D2}";

    /// <summary>Cria as partições dos meses de <paramref name="from"/> até <paramref name="to"/> (inclusive).</summary>
    public async Task EnsurePartitionsAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var month = new DateTimeOffset(from.Year, from.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var last = new DateTimeOffset(to.Year, to.Month, 1, 0, 0, 0, TimeSpan.Zero);
        for (; month <= last; month = month.AddMonths(1))
        {
            var sql =
                $"CREATE TABLE IF NOT EXISTS audit.{PartitionName(month)} PARTITION OF audit.access_logs " +
                $"FOR VALUES FROM ('{month.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}') TO ('{month.AddMonths(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}')";
            try
            {
                await db.Database.ExecuteSqlRawAsync(sql, cancellationToken);
            }
            catch (Npgsql.PostgresException ex)
            {
                // Ex.: a partição padrão já tem linhas desse mês (a rotina ficou parada). Os registros seguem na padrão.
                logger.LogWarning(ex, "Não foi possível criar a partição {Partition}", PartitionName(month));
            }
        }
    }

    /// <summary>Apaga os registros anteriores a 6 meses. Devolve quantas partições foram derrubadas.</summary>
    public async Task<int> ExpireAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var cutoff = AccessLog.RetentionCutoff(now);
        var partitions = await db.Database.SqlQueryRaw<string>(
                "SELECT c.relname AS \"Value\" FROM pg_inherits i JOIN pg_class c ON c.oid = i.inhrelid JOIN pg_class p ON p.oid = i.inhparent " +
                "JOIN pg_namespace n ON n.oid = p.relnamespace WHERE n.nspname = 'audit' AND p.relname = 'access_logs'")
            .ToListAsync(cancellationToken);

        var dropped = 0;
        foreach (var name in partitions.Where(p => System.Text.RegularExpressions.Regex.IsMatch(p, @"^access_logs_y\d{4}m\d{2}$")))
        {
            var month = new DateTimeOffset(int.Parse(name[13..17], CultureInfo.InvariantCulture), int.Parse(name[18..20], CultureInfo.InvariantCulture), 1, 0, 0, 0, TimeSpan.Zero);
            if (month.AddMonths(1) <= cutoff)
            {
                var drop = "DROP TABLE audit." + name; // nome validado acima (só dígitos no sufixo)
                await db.Database.ExecuteSqlRawAsync(drop, cancellationToken);
                dropped++;
            }
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET LOCAL mawi.audit_expiring = 'on'", cancellationToken);
        var deleted = await db.Database.ExecuteSqlRawAsync("DELETE FROM audit.access_logs WHERE occurred_at < {0}", [cutoff], cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation("Registros de acesso: {Dropped} partições derrubadas e {Deleted} linhas apagadas (antes de {Cutoff})", dropped, deleted, cutoff);
        return dropped;
    }
}

/// <summary>Rotina diária: prepara as partições dos próximos meses e expira as antigas.</summary>
internal sealed class AccessLogRetentionJob(IServiceScopeFactory scopes, IClock clock, ILogger<AccessLogRetentionJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(24));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var retention = scope.ServiceProvider.GetRequiredService<AccessLogRetention>();
                var now = clock.UtcNow;
                await retention.EnsurePartitionsAsync(now, now.AddMonths(2), stoppingToken);
                await retention.ExpireAsync(now, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Falha na rotina de registros de acesso");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
