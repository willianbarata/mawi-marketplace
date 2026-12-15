using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Mawi.Market.Infrastructure.Idempotency;

/// <summary>Usado apenas pelo "dotnet ef migrations add".</summary>
internal sealed class IdempotencyDbContextDesignFactory : IDesignTimeDbContextFactory<IdempotencyDbContext>
{
    public IdempotencyDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<IdempotencyDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", IdempotencyDbContext.Schema))
            .UseSnakeCaseNamingConvention()
            .Options);
}
