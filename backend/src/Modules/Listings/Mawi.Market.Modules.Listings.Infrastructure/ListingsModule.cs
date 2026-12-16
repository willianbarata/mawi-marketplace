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
using Mawi.Market.Modules.Listings.Application;
using Mawi.Market.Modules.Listings.Contracts;
using Mawi.Market.Modules.Listings.Infrastructure.Persistence;
using Mawi.Market.Modules.Taxonomy.Contracts;
using Mawi.Market.Application.Pagination;
using Mawi.Market.Web;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Modules;

namespace Mawi.Market.Modules.Listings.Infrastructure;

/// <summary>Módulo Desapega: ciclo do anúncio, fotos sem EXIF, validade 60 dias, limites V0/V1 e duplicatas (SPEC-CLS-001).</summary>
public sealed class ListingsModule : IModule, IModuleMigrator
{
    public string Code => ListingsModuleInfo.Code;

    public bool IsCore => false;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<ListingsDbContext>(
            ListingsModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);

        var options = configuration.GetSection(ListingsOptions.Section).Get<ListingsOptions>() ?? new ListingsOptions();
        services.AddSingleton(options);
        services.AddScoped<IListingsStore, ListingsStore>();
        services.AddScoped<IListingsEngagementStore, ListingsEngagementStore>();
        services.AddScoped<ListingRules>();
        services.AddScoped<IListingModerationGate, DefaultListingModerationGate>();
        services.AddScoped<IListingBoostDirectory, DefaultListingBoostDirectory>();
        services.AddScoped<IProfessionalPlanDirectory, DefaultProfessionalPlanDirectory>();
        services.AddScoped<IListingModerationCallback, ListingsModerationCallback>();
        services.AddScoped<ICategoryUsage, ListingsCategoryUsage>();
        services.AddScoped<IListingsSearchSource, ListingsSearchSource>();
        services.AddHandlersFromAssembly(typeof(ListingsOptions).Assembly);

        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<ListingsDbContext>>();
            if (options.ExpirationJobEnabled)
            {
                services.AddSingleton<IHostedService, ListingExpirationJob>();
            }
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        var pub = api.MapGroup("/public/listings")
            .WithTags("PublicListings")
            .AllowAnonymous()
            .RequireRateLimiting(WebComposition.PublicRateLimit);

        pub.MapGet("", async (string? city, string? state, Guid? categoryId, int? page, int? pageSize, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListPublicListingsQuery(city, state, categoryId, page ?? 1, pageSize ?? 20), ct)).ToHttp())
            .CacheOutput(PublicCache.Short)
            .Produces<PagedResult<PublicListingCardDto>>()
            .WithName("ListPublicListings");

        pub.MapGet("/{slug}", async (string slug, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new GetPublicListingQuery(slug), ct)).ToHttp())
            .CacheOutput(PublicCache.Short)
            .Produces<PublicListingDetailDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetPublicListing");

        var mine = api.MapGroup("/me/listings").WithTags("MyListings").RequireAuthorization();

        mine.MapGet("", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListMyListingsQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<MyListingDto>>()
            .WithName("ListMyListings");

        mine.MapGet("/{id:guid}", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new GetMyListingQuery(id), ct)).ToHttp())
            .Produces<MyListingDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetMyListing");

        mine.MapPost("", async (ListingInput body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new CreateListingCommand(body), ct)).ToCreated(l => $"/api/v1/me/listings/{l.Id}"))
            .Produces<MyListingDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .WithName("CreateListing");

        mine.MapPut("/{id:guid}", async (Guid id, ListingInput body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new UpdateListingCommand(id, body), ct)).ToHttp())
            .Produces<MyListingDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .WithName("UpdateListing");

        mine.MapPost("/{id:guid}/photos", async (Guid id, IFormFile file, IDispatcher d, CancellationToken ct) =>
            {
                await using var ms = new MemoryStream();
                await file.CopyToAsync(ms, ct);
                return (await d.Send(new UploadListingPhotoCommand(id, ms.ToArray()), ct)).ToHttp();
            })
            .DisableAntiforgery()
            .Produces<MyListingDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .WithName("UploadListingPhoto");

        mine.MapDelete("/{id:guid}/photos/{photoId:guid}", async (Guid id, Guid photoId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new DeleteListingPhotoCommand(id, photoId), ct)).ToHttp())
            .Produces<MyListingDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("DeleteListingPhoto");

        mine.MapPut("/{id:guid}/photos/order", async (Guid id, ReorderPhotosBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ReorderListingPhotosCommand(id, body.PhotoIds), ct)).ToHttp())
            .Produces<MyListingDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("ReorderListingPhotos");

        mine.MapPost("/{id:guid}/publish", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new PublishListingCommand(id), ct)).ToHttp())
            .Produces<MyListingDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .WithName("PublishListing");

        mine.MapPost("/{id:guid}/pause", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new PauseListingCommand(id), ct)).ToHttp())
            .Produces<MyListingDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("PauseListing");

        mine.MapPost("/{id:guid}/resume", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ResumeListingCommand(id), ct)).ToHttp())
            .Produces<MyListingDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("ResumeListing");

        mine.MapPost("/{id:guid}/renew", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new RenewListingCommand(id), ct)).ToHttp())
            .Produces<MyListingDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("RenewListing");

        mine.MapPost("/{id:guid}/mark-sold", async (Guid id, MarkSoldBody? body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new MarkListingSoldCommand(id, body?.BuyerAccountId), ct)).ToHttp())
            .Produces<MyListingDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("MarkListingSold");

        mine.MapDelete("/{id:guid}", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new DeleteListingCommand(id), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("DeleteListing");

        mine.MapGet("/favorites", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListMyFavoritesQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<PublicListingCardDto>>()
            .WithName("ListMyFavoriteListings");

        mine.MapPut("/favorites/{listingId:guid}", async (Guid listingId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new AddListingFavoriteCommand(listingId), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("AddListingFavorite");

        mine.MapDelete("/favorites/{listingId:guid}", async (Guid listingId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new RemoveListingFavoriteCommand(listingId), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("RemoveListingFavorite");

        mine.MapGet("/alerts", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListMySavedSearchAlertsQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<SavedSearchAlertDto>>()
            .WithName("ListMySavedSearchAlerts");

        mine.MapPost("/alerts", async (CreateSavedSearchAlertInput body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new CreateSavedSearchAlertCommand(body), ct)).ToCreated(a => $"/api/v1/me/listings/alerts/{a.Id}"))
            .Produces<SavedSearchAlertDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("CreateSavedSearchAlert");

        mine.MapDelete("/alerts/{alertId:guid}", async (Guid alertId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new DeleteSavedSearchAlertCommand(alertId), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("DeleteSavedSearchAlert");

        api.MapPost("/admin/listings/process-expirations", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ProcessListingExpirationsCommand(), ct)).ToHttp())
            .WithTags("BackofficeListings")
            .RequirePermission(ListingsPermissions.Manage)
            .Produces<ListingExpirationsResultDto>()
            .WithName("ProcessListingExpirations");
    }

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        await services.GetRequiredService<ListingsDbContext>().Database.MigrateAsync(cancellationToken);
}

public sealed record ReorderPhotosBody(IReadOnlyList<Guid> PhotoIds);

public sealed record MarkSoldBody(Guid? BuyerAccountId);
