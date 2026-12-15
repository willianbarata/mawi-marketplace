using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Mawi.Market.Infrastructure.Persistence;

public sealed class DatabaseOptions
{
    public const string Section = "Database";

    /// <summary>Conexão do usuário da aplicação (não é dono das tabelas).</summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>Conexão do usuário de migrações (dono dos schemas).</summary>
    public string MigrationsConnectionString { get; set; } = string.Empty;
}

public static class ModuleDbContextRegistration
{
    /// <summary>
    /// Teto do pool quando a cadeia de conexão não define "Maximum Pool Size". O padrão do Npgsql (100) é igual ao
    /// max_connections padrão do PostgreSQL: sob pico, o servidor recusava conexões (53300) e as requisições viravam 500.
    /// Abaixo do limite do servidor, o excesso espera no pool (até o Timeout da conexão) em vez de falhar.
    /// </summary>
    public const int DefaultMaxPoolSize = 40;

    private static readonly ConcurrentDictionary<string, string> PooledConnectionStrings = new();

    /// <summary>Registra o DbContext de um módulo com as convenções da plataforma.</summary>
    public static IServiceCollection AddModuleDbContext<TContext>(this IServiceCollection services, string schema, Func<IServiceProvider, string> connectionString)
        where TContext : ModuleDbContext
    {
        services.AddDbContext<TContext>((sp, options) =>
        {
            options
                .UseNpgsql(WithPoolLimit(connectionString(sp)), npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", schema).UseNetTopologySuite())
                .UseSnakeCaseNamingConvention();
        });

        return services;
    }

    /// <summary>Aplica <see cref="DefaultMaxPoolSize"/> se a cadeia não define o tamanho do pool (o valor explícito vale).</summary>
    public static string WithPoolLimit(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return connectionString;
        }

        return PooledConnectionStrings.GetOrAdd(connectionString, cs =>
        {
            var explicitSize = cs.Contains("Maximum Pool Size", StringComparison.OrdinalIgnoreCase) || cs.Contains("Max Pool Size", StringComparison.OrdinalIgnoreCase) || cs.Contains("MaxPoolSize", StringComparison.OrdinalIgnoreCase);
            return explicitSize ? cs : new NpgsqlConnectionStringBuilder(cs) { MaxPoolSize = DefaultMaxPoolSize }.ConnectionString;
        });
    }
}
