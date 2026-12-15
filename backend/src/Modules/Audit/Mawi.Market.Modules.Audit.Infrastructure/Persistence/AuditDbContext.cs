using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Application.Pagination;
using Mawi.Market.Infrastructure;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Audit.Application;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Audit.Domain;

namespace Mawi.Market.Modules.Audit.Infrastructure.Persistence;

/// <summary>
/// Schema "audit" (SPEC-AUD-001 §6.4). <c>access_logs</c> é particionada por mês (criada por SQL na migração);
/// gatilhos no banco recusam alteração e exclusão fora da rotina de expiração (RN-AUD-03).
/// </summary>
public sealed class AuditDbContext(DbContextOptions<AuditDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services)
{
    public override string Schema => AuditModuleInfo.Schema;

    public DbSet<AccessLog> AccessLogs => Set<AccessLog>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
}

internal sealed class AccessLogConfiguration : IEntityTypeConfiguration<AccessLog>
{
    public void Configure(EntityTypeBuilder<AccessLog> builder)
    {
        builder.ToTable("access_logs");
        builder.HasKey(x => new { x.Id, x.OccurredAt });
        builder.Property(x => x.IpAddress).HasMaxLength(45);
        builder.Property(x => x.DeviceId).HasMaxLength(100);
        builder.Property(x => x.UserAgent).HasMaxLength(300);
        builder.Property(x => x.Action).HasMaxLength(300);
        builder.HasIndex(x => new { x.AccountId, x.OccurredAt });
    }
}

internal sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.ToTable("audit_entries");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.EntityType).HasMaxLength(50);
        builder.Property(x => x.Action).HasMaxLength(100);
        builder.Property(x => x.Before).HasColumnType("jsonb");
        builder.Property(x => x.After).HasColumnType("jsonb");
        builder.HasIndex(x => new { x.SellerId, x.OccurredAt });
        builder.HasIndex(x => new { x.EntityId, x.OccurredAt });
    }
}

internal sealed class AuditStore(AuditDbContext db) : IAuditStore
{
    public async Task<PagedResult<AccessLog>> SearchAccessLogsAsync(Guid accountId, DateTimeOffset from, DateTimeOffset to, PageRequest page, CancellationToken cancellationToken)
    {
        var query = db.AccessLogs.AsNoTracking().Where(l => l.AccountId == accountId && l.OccurredAt >= from && l.OccurredAt < to);
        var total = await query.LongCountAsync(cancellationToken);
        var items = await query.OrderByDescending(l => l.OccurredAt).Skip(page.Skip).Take(page.SafePageSize).ToListAsync(cancellationToken);
        return new PagedResult<AccessLog>(items, page.SafePage, page.SafePageSize, total);
    }

    public async Task<PagedResult<AuditEntry>> ListEntriesAsync(Guid? sellerId, Guid? entityId, PageRequest page, CancellationToken cancellationToken)
    {
        var query = db.AuditEntries.AsNoTracking();
        if (sellerId is { } seller)
        {
            query = query.Where(e => e.SellerId == seller);
        }

        if (entityId is { } entity)
        {
            query = query.Where(e => e.EntityId == entity);
        }

        var total = await query.LongCountAsync(cancellationToken);
        var items = await query.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id).Skip(page.Skip).Take(page.SafePageSize).ToListAsync(cancellationToken);
        return new PagedResult<AuditEntry>(items, page.SafePage, page.SafePageSize, total);
    }

    public Task<bool> EntryExistsAsync(Guid id, CancellationToken cancellationToken) => db.AuditEntries.AnyAsync(e => e.Id == id, cancellationToken);

    public void Add(AuditEntry entry) => db.AuditEntries.Add(entry);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

internal sealed class AuditDbContextDesignFactory : IDesignTimeDbContextFactory<AuditDbContext>
{
    public AuditDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection().AddMarketInfrastructure().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<AuditDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", AuditModuleInfo.Schema).UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new AuditDbContext(options, services);
    }
}
