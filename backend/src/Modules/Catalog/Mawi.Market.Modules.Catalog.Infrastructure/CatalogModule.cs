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
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Catalog.Application;
using Mawi.Market.Modules.Catalog.Contracts;
using Mawi.Market.Modules.Catalog.Infrastructure.Persistence;
using Mawi.Market.Modules.Taxonomy.Contracts;
using Mawi.Market.Web;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Modules;
using Mawi.Market.Web.Sellers;

namespace Mawi.Market.Modules.Catalog.Infrastructure;

/// <summary>Catálogo da loja: cardápio, complementos e disponibilidade (SPEC-CAT-001).</summary>
public sealed class CatalogModule : IModule, IModuleMigrator
{
    public string Code => CatalogModuleInfo.Code;

    public bool IsCore => true;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<CatalogDbContext>(
            CatalogModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);
        services.AddScoped<ICatalogStore, CatalogStore>();
        services.AddScoped<ItemRules>();
        services.AddScoped<ICategoryUsage, CatalogCategoryUsage>();
        services.AddScoped<IMenuPricing, MenuPricing>();
        services.AddHandlersFromAssembly(typeof(ICatalogStore).Assembly);
        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<CatalogDbContext>>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        api.MapGet("/public/sellers/{slug}/menu", async (string slug, IDispatcher dispatcher, HttpContext http, CancellationToken ct) =>
            {
                // Cache curto: "esgotado" chega ao consumidor em até 5 s (CA-CAT-05): 2 s no servidor + 3 s no navegador/CDN.
                http.Response.Headers.CacheControl = "public, max-age=3";
                return (await dispatcher.Send(new GetPublicMenuQuery(slug), ct)).ToHttp();
            })
            .WithTags("Public")
            .AllowAnonymous()
            .RequireRateLimiting(WebComposition.PublicRateLimit)
            .CacheOutput(PublicCache.Short)
            .Produces<PublicMenuDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetPublicMenu");

        var catalog = api.MapGroup("/seller/catalog").WithTags("Catalog").RequireSeller();

        catalog.MapGet("/menu", async (IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new GetSellerMenuQuery(), ct)).ToHttp())
            .Produces<SellerMenuDto>()
            .WithName("GetSellerMenu");

        catalog.MapPut("/menu", async (MenuLayoutRequest body, IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new SetMenuLayoutCommand(body), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("SetMenuLayout");

        catalog.MapGet("/items", async (IDispatcher dispatcher, CancellationToken ct) =>
                Menu(await dispatcher.Send(new GetSellerMenuQuery(), ct), m => m.Items))
            .Produces<IReadOnlyList<ItemDto>>()
            .WithName("ListCatalogItems");

        catalog.MapPost("/items", async (ItemRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new CreateItemCommand(body), ct)).ToCreated(i => $"/api/v1/seller/catalog/items/{i.Id}"))
            .Produces<ItemRefDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .WithName("CreateCatalogItem");

        catalog.MapPatch("/items/{id:guid}", async (Guid id, ItemRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new UpdateItemCommand(id, body), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .WithName("UpdateCatalogItem");

        catalog.MapPost("/items/{id:guid}/photos", async (Guid id, IFormFile file, IDispatcher dispatcher, CancellationToken ct) =>
            {
                var bytes = await Files.ReadAsync(file, Mawi.Market.Application.Abstractions.FileKinds.MaxImageBytes, ct);
                return bytes.IsFailure ? ResultExtensions.Problem(bytes.Error) : (await dispatcher.Send(new UploadItemPhotoCommand(id, bytes.Value), ct)).ToHttp();
            })
            .DisableAntiforgery()
            .Accepts<IFormFile>("multipart/form-data")
            .Produces<ItemDto>()
            .ProducesValidationProblem()
            .WithName("UploadCatalogItemPhoto");

        catalog.MapDelete("/items/{id:guid}/photos/{photoId:guid}", async (Guid id, Guid photoId, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new DeleteItemPhotoCommand(id, photoId), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("DeleteCatalogItemPhoto");

        catalog.MapDelete("/items/{id:guid}", async (Guid id, IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new DeleteItemCommand(id), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("DeleteCatalogItem");

        catalog.MapPost("/items/{id:guid}/publish", async (Guid id, IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new PublishItemCommand(id), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .WithName("PublishCatalogItem");

        catalog.MapPost("/items/{id:guid}/deactivate", async (Guid id, IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new DeactivateItemCommand(id), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("DeactivateCatalogItem");

        catalog.MapPost("/items/{id:guid}/sold-out", async (Guid id, IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new SetItemSoldOutCommand(id, true), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("MarkItemSoldOut");

        catalog.MapPost("/items/{id:guid}/available", async (Guid id, IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new SetItemSoldOutCommand(id, false), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("MarkItemAvailable");

        catalog.MapGet("/option-groups", async (IDispatcher dispatcher, CancellationToken ct) =>
                Menu(await dispatcher.Send(new GetSellerMenuQuery(), ct), m => m.OptionGroups))
            .Produces<IReadOnlyList<OptionGroupDto>>()
            .WithName("ListOptionGroups");

        catalog.MapPost("/option-groups", async (OptionGroupRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new UpsertOptionGroupCommand(null, body), ct)).ToCreated(g => $"/api/v1/seller/catalog/option-groups/{g.Id}"))
            .Produces<OptionGroupDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .WithName("CreateOptionGroup");

        catalog.MapPatch("/option-groups/{id:guid}", async (Guid id, OptionGroupRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new UpsertOptionGroupCommand(id, body), ct)).ToHttp())
            .Produces<OptionGroupDto>()
            .ProducesValidationProblem()
            .WithName("UpdateOptionGroup");
    }

    private static IResult Menu<T>(Mawi.Market.SharedKernel.Results.Result<SellerMenuDto> menu, Func<SellerMenuDto, T> pick) =>
        menu.IsSuccess ? Results.Ok(pick(menu.Value)) : ResultExtensions.Problem(menu.Error);

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        await services.GetRequiredService<CatalogDbContext>().Database.MigrateAsync(cancellationToken);
}
