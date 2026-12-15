using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Mawi.Market.Web.Modules;

/// <summary>
/// Contrato de registro de um módulo (bounded context). O host da API só conhece esta interface.
/// </summary>
public interface IModule
{
    /// <summary>Código estável do módulo (ex.: "catalog", "pos").</summary>
    string Code { get; }

    /// <summary>Módulos de núcleo estão sempre ativos; os comerciais dependem de contratação.</summary>
    bool IsCore { get; }

    void Register(IServiceCollection services, IConfiguration configuration);

    void MapEndpoints(IEndpointRouteBuilder api);
}

/// <summary>Executa migrações do módulo (usado pelo comando <c>migrate</c> do host).</summary>
public interface IModuleMigrator
{
    string Code { get; }

    Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken);
}
