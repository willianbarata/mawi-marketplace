using Microsoft.EntityFrameworkCore;
using Mawi.Market.Infrastructure.Idempotency;
using Mawi.Market.Web.Modules;

namespace Mawi.Market.Api;

/// <summary>Comando "migrate": extensões do banco, tabelas de infraestrutura e migrações de cada módulo.</summary>
public static class DatabaseMigrator
{
    public static async Task RunAsync(IServiceProvider root, IReadOnlyList<IModule> modules, ILogger logger, CancellationToken cancellationToken = default)
    {
        await using var scope = root.CreateAsyncScope();
        var services = scope.ServiceProvider;

        var idempotency = services.GetRequiredService<IdempotencyDbContext>();
        // PostGIS (geografia — docs/10 §4) e pg_trgm (busca auxiliar) antes de qualquer módulo.
        await idempotency.Database.ExecuteSqlRawAsync("CREATE EXTENSION IF NOT EXISTS postgis; CREATE EXTENSION IF NOT EXISTS pg_trgm;", cancellationToken);
        await idempotency.Database.MigrateAsync(cancellationToken);
        logger.LogInformation("Migrações de infraestrutura aplicadas");

        foreach (var migrator in modules.OfType<IModuleMigrator>())
        {
            await migrator.MigrateAsync(services, cancellationToken);
            logger.LogInformation("Migrações do módulo {Module} aplicadas", migrator.Code);
        }
    }
}
