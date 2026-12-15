using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Mawi.Market.Application;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Application.Pagination;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Audit.Application;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Audit.Infrastructure.Persistence;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Modules;
using Mawi.Market.Web.Sellers;

namespace Mawi.Market.Modules.Audit.Infrastructure;

/// <summary>Trilha de auditoria e registros de acesso (SPEC-AUD-001).</summary>
public sealed class AuditModule : IModule, IModuleMigrator
{
    public string Code => AuditModuleInfo.Code;

    public bool IsCore => true;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<AuditDbContext>(
            AuditModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);
        services.AddScoped<IAuditStore, AuditStore>();
        services.AddScoped<IAuditTrail, AuditTrail>();
        services.AddScoped<AccessLogRetention>();

        // A fila de acessos sempre grava (inclusive nos testes): perder registro descumpre o Marco Civil.
        services.AddSingleton<AccessLogBuffer>();
        services.AddSingleton<IAccessLog>(sp => sp.GetRequiredService<AccessLogBuffer>());
        services.AddSingleton<IHostedService, AccessLogWriter>();

        services.AddHandlersFromAssembly(typeof(IAuditStore).Assembly);
        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<AuditDbContext>>();
            services.AddSingleton<IHostedService, AccessLogRetentionJob>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        api.MapGet("/admin/access-logs", async (string account, DateTimeOffset? from, DateTimeOffset? to, int? page, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new SearchAccessLogsQuery(account, from, to, page ?? 1), ct)).ToHttp())
            .WithTags("Backoffice")
            .RequirePermission(AuditPermissions.Legal)
            .Produces<PagedResult<AccessLogDto>>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("SearchAccessLogs");

        api.MapGet("/admin/audit", async (Guid? sellerId, Guid? entityId, int? page, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ListAuditTrailQuery(sellerId, entityId, page ?? 1), ct)).ToHttp())
            .WithTags("Backoffice")
            .RequirePermission(AuditPermissions.Read)
            .Produces<PagedResult<AuditEntryDto>>()
            .ProducesValidationProblem()
            .WithName("ListAuditTrail");

        api.MapGet("/seller/audit", async (int? page, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ListMySellerAuditTrailQuery(page ?? 1), ct)).ToHttp())
            .WithTags("Store")
            .RequireSeller()
            .Produces<PagedResult<AuditEntryDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("ListSellerAuditTrail");
    }

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<AuditDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}
