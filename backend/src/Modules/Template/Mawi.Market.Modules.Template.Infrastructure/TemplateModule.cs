using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Mawi.Market.Application;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Application.Pagination;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Template.Application;
using Mawi.Market.Modules.Template.Contracts;
using Mawi.Market.Modules.Template.Domain;
using Mawi.Market.Modules.Template.Infrastructure.Persistence;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Idempotency;
using Mawi.Market.Web.Modules;
using Mawi.Market.Web.Sellers;

namespace Mawi.Market.Modules.Template.Infrastructure;

/// <summary>Módulo modelo: copie e renomeie ao criar um módulo novo.</summary>
public sealed class TemplateModule : IModule, IModuleMigrator
{
    public string Code => TemplateModuleInfo.Code;

    public bool IsCore => true;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<TemplateDbContext>(
            TemplateModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);
        services.AddScoped<ITemplateItemRepository, TemplateItemRepository>();
        services.AddScoped<ITemplateItemQueries, TemplateItemQueries>();
        services.AddHandlersFromAssembly(typeof(ITemplateItemQueries).Assembly);
        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<TemplateDbContext>>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        // Rotas de vendedor: /seller/* com X-Seller-Id (docs/11-convencoes.md §1).
        var group = api.MapGroup("/seller/template/items").WithTags("Template").RequireSeller();

        group.MapGet("/", async (string? q, int? page, int? pageSize, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ListTemplateItemsQuery(q, page ?? 1, pageSize ?? 25), ct)).ToHttp())
            .Produces<PagedResult<TemplateItemDto>>()
            .WithName("ListTemplateItems");

        group.MapGet("/{id:guid}", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new GetTemplateItemQuery(id), ct)).ToHttp())
            .Produces<TemplateItemDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetTemplateItem");

        group.MapPost("/", async (TemplateItemRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new CreateTemplateItemCommand(body.Name, body.PriceCents), ct))
                    .ToCreated(id => $"/api/v1/seller/template/items/{id}"))
            .WithIdempotency(required: false)
            .Produces<Guid>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("CreateTemplateItem");

        group.MapPut("/{id:guid}", async (Guid id, TemplateItemRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new UpdateTemplateItemCommand(id, body.Name, body.PriceCents), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("UpdateTemplateItem");

        group.MapDelete("/{id:guid}", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new DeleteTemplateItemCommand(id), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("DeleteTemplateItem");
    }

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<TemplateDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}

public sealed record TemplateItemRequest(string Name, long PriceCents);
