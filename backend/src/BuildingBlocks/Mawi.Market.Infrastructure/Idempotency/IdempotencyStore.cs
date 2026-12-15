using Microsoft.EntityFrameworkCore;
using Npgsql;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Infrastructure.Idempotency;

/// <summary>Resposta guardada para uma chave de idempotência (docs/10-arquitetura.md §8).</summary>
public sealed class IdempotencyRecord
{
    public Guid ScopeId { get; set; }

    public string Key { get; set; } = string.Empty;

    public string RequestHash { get; set; } = string.Empty;

    public int? StatusCode { get; set; }

    public string? ContentType { get; set; }

    public byte[]? Body { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>Tabela de infraestrutura no schema "infra" (fora dos módulos, a chave inclui o usuário).</summary>
public sealed class IdempotencyDbContext(DbContextOptions<IdempotencyDbContext> options) : DbContext(options)
{
    public const string Schema = "infra";

    public DbSet<IdempotencyRecord> Records => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<IdempotencyRecord>(b =>
        {
            b.ToTable("idempotency_records");
            b.HasKey(x => new { x.ScopeId, x.Key });
            b.Property(x => x.Key).HasMaxLength(100);
            b.Property(x => x.RequestHash).HasMaxLength(64);
            b.Property(x => x.ContentType).HasMaxLength(100);
            b.HasIndex(x => x.CreatedAt);
        });
    }
}

public enum IdempotencyStartResult
{
    Started,
    Completed,
    InProgress,
    KeyReusedWithDifferentRequest,
}

public interface IIdempotencyStore
{
    Task<(IdempotencyStartResult Result, IdempotencyRecord? Record)> TryStartAsync(Guid scopeId, string key, string requestHash, CancellationToken cancellationToken);

    Task CompleteAsync(Guid scopeId, string key, int statusCode, string? contentType, byte[] body, CancellationToken cancellationToken);

    Task ReleaseAsync(Guid scopeId, string key, CancellationToken cancellationToken);
}

public sealed class IdempotencyStore(IdempotencyDbContext db, IClock clock) : IIdempotencyStore
{
    public static readonly TimeSpan Retention = TimeSpan.FromHours(24);

    public async Task<(IdempotencyStartResult Result, IdempotencyRecord? Record)> TryStartAsync(
        Guid scopeId, string key, string requestHash, CancellationToken cancellationToken)
    {
        var existing = await db.Records.AsNoTracking().SingleOrDefaultAsync(r => r.ScopeId == scopeId && r.Key == key, cancellationToken);
        if (existing is not null && existing.CreatedAt < clock.UtcNow - Retention)
        {
            await db.Records.Where(r => r.ScopeId == scopeId && r.Key == key).ExecuteDeleteAsync(cancellationToken);
            existing = null;
        }

        if (existing is not null)
        {
            if (existing.RequestHash != requestHash)
            {
                return (IdempotencyStartResult.KeyReusedWithDifferentRequest, existing);
            }

            return existing.CompletedAt is null
                ? (IdempotencyStartResult.InProgress, existing)
                : (IdempotencyStartResult.Completed, existing);
        }

        db.Records.Add(new IdempotencyRecord { ScopeId = scopeId, Key = key, RequestHash = requestHash, CreatedAt = clock.UtcNow });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return (IdempotencyStartResult.Started, null);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Outra requisição com a mesma chave chegou junto.
            db.ChangeTracker.Clear();
            return (IdempotencyStartResult.InProgress, null);
        }
    }

    public async Task CompleteAsync(Guid scopeId, string key, int statusCode, string? contentType, byte[] body, CancellationToken cancellationToken)
    {
        await db.Records
            .Where(r => r.ScopeId == scopeId && r.Key == key)
            .ExecuteUpdateAsync(
                s => s.SetProperty(r => r.StatusCode, statusCode)
                    .SetProperty(r => r.ContentType, contentType)
                    .SetProperty(r => r.Body, body)
                    .SetProperty(r => r.CompletedAt, clock.UtcNow),
                cancellationToken);
    }

    public Task ReleaseAsync(Guid scopeId, string key, CancellationToken cancellationToken) =>
        db.Records.Where(r => r.ScopeId == scopeId && r.Key == key && r.CompletedAt == null).ExecuteDeleteAsync(cancellationToken);
}
