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
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Sellers.Application;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Modules.Sellers.Domain;
using Mawi.Market.Modules.Sellers.Infrastructure.Persistence;
using Mawi.Market.Web;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Modules;
using Mawi.Market.Web.Sellers;

namespace Mawi.Market.Modules.Sellers.Infrastructure;

/// <summary>Cadastro, verificação e equipe da loja (SPEC-SEL-001).</summary>
public sealed class SellersModule : IModule, IModuleMigrator
{
    public string Code => SellersModuleInfo.Code;

    public bool IsCore => true;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<SellersDbContext>(
            SellersModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);
        services.AddScoped<ISellersUnitOfWork>(sp => sp.GetRequiredService<SellersDbContext>());
        services.AddScoped<ISellerRepository, SellerRepository>();
        services.AddScoped<ISellerDirectory, SellerDirectory>();
        services.AddScoped<ISellerSearchSource, SellerSearchSource>();
        services.AddScoped<IStoreAvailability, StoreAvailability>();
        services.AddScoped<ISellerPartnerGateway, SellerPartnerGateway>();

        var options = configuration.GetSection(SellersOptions.Section).Get<SellersOptions>() ?? new SellersOptions();
        services.AddSingleton(options);
        if (string.Equals(options.CnpjProvider, "brasilapi", StringComparison.OrdinalIgnoreCase))
        {
            services.AddHttpClient<ICnpjLookup, BrasilApiCnpjLookup>(c =>
            {
                c.BaseAddress = new Uri("https://brasilapi.com.br/");
                c.Timeout = TimeSpan.FromSeconds(10);
            });
        }
        else
        {
            services.AddSingleton<SimulatedCnpjLookup>();
            services.AddSingleton<ICnpjLookup>(sp => sp.GetRequiredService<SimulatedCnpjLookup>());
        }

        services.AddHandlersFromAssembly(typeof(SellersOptions).Assembly);
        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<SellersDbContext>>();
            services.AddSingleton<IHostedService, LicenseExpirationJob>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        var mine = api.MapGroup("/me").WithTags("MyStores").RequireAuthorization();

        mine.MapGet("/sellers", async (IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new ListMySellersQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<MySellerDto>>()
            .WithName("ListMySellers");

        mine.MapPost("/sellers", async (CreateSellerRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new CreateSellerCommand(body.Cnpj), ct)).ToCreated(s => $"/api/v1/seller/profile"))
            .Produces<MySellerDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("CreateSeller");

        mine.MapGet("/invitations", async (IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new ListMyInvitationsQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<MyInvitationDto>>()
            .WithName("ListMyInvitations");

        mine.MapPost("/invitations/{id:guid}/accept", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new AcceptInvitationCommand(id), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("AcceptInvitation");

        var store = api.MapGroup("/seller").WithTags("Store").RequireSeller();

        store.MapGet("/profile", async (IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new GetSellerProfileQuery(), ct)).ToHttp())
            .Produces<SellerProfileDto>()
            .WithName("GetSellerProfile");

        store.MapPatch("/profile", async (UpdateSellerProfileCommand body, IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(body, ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("UpdateSellerProfile");

        MapBrandImage(store, "logo", StoreImageSlot.Logo, "UploadSellerLogo", "DeleteSellerLogo");
        MapBrandImage(store, "cover", StoreImageSlot.Cover, "UploadSellerCover", "DeleteSellerCover");

        store.MapPut("/payout", async (PayoutRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new SetPayoutCommand(body.PixKey), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("SetSellerPayout");

        store.MapPost("/submit", async (IDispatcher dispatcher, CancellationToken ct) =>
            {
                var result = await dispatcher.Send(new SubmitSellerCommand(), ct);
                return result.IsSuccess ? Results.Accepted() : ResultExtensions.Problem(result.Error);
            })
            .Produces(StatusCodes.Status202Accepted)
            .ProducesValidationProblem()
            .WithName("SubmitSeller");

        store.MapGet("/members", async (IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new ListMembersQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<MemberDto>>()
            .WithName("ListSellerMembers");

        store.MapPatch("/members/{accountId:guid}", async (Guid accountId, RoleRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ChangeMemberRoleCommand(accountId, body.Role), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("ChangeSellerMemberRole");

        store.MapDelete("/members/{accountId:guid}", async (Guid accountId, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new RemoveMemberCommand(accountId), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("RemoveSellerMember");

        store.MapGet("/invitations", async (IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new ListInvitationsQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<InvitationDto>>()
            .WithName("ListSellerInvitations");

        store.MapPost("/invitations", async (InviteRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new InviteMemberCommand(body.Phone, body.Role), ct)).ToCreated(_ => "/api/v1/seller/invitations"))
            .Produces<InvitationDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .WithName("InviteSellerMember");

        store.MapDelete("/invitations/{id:guid}", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new RevokeInvitationCommand(id), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("RevokeSellerInvitation");

        store.MapGet("/licenses", async (IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new ListLicensesQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<LicenseDto>>()
            .WithName("ListSellerLicenses");

        store.MapPost("/licenses", async (AddLicenseCommand body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(body, ct)).ToCreated(_ => "/api/v1/seller/licenses"))
            .Produces<LicenseDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .WithName("AddSellerLicense");

        store.MapPost("/licenses/{id:guid}/document", async (Guid id, IFormFile file, IDispatcher dispatcher, CancellationToken ct) =>
            {
                var bytes = await Files.ReadAsync(file, FileKinds.MaxDocumentBytes, ct);
                return bytes.IsFailure ? ResultExtensions.Problem(bytes.Error) : (await dispatcher.Send(new UploadLicenseDocumentCommand(id, bytes.Value), ct)).ToHttp();
            })
            .DisableAntiforgery()
            .Accepts<IFormFile>("multipart/form-data")
            .Produces<LicenseDto>()
            .ProducesValidationProblem()
            .WithName("UploadSellerLicenseDocument");

        store.MapGet("/licenses/{id:guid}/document", async (Guid id, IDispatcher dispatcher, IFileStorage files, HttpContext http, CancellationToken ct) =>
            {
                var found = await dispatcher.Send(new GetLicenseDocumentQuery(null, id), ct);
                return found.IsFailure ? ResultExtensions.Problem(found.Error) : await Files.ServeAsync(files, found.Value.Key, ct, context: http);
            })
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetSellerLicenseDocument");

        store.MapGet("/opening-hours", async (IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new GetStoreHoursQuery(), ct)).ToHttp())
            .Produces<StoreHoursDto>()
            .WithName("GetStoreHours");

        store.MapPut("/opening-hours", async (SetOpeningHoursCommand body, IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(body, ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("SetStoreHours");

        store.MapPost("/pause", async (PauseRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new SwitchStoreCommand(StoreSwitch.Pause, body.Minutes, body.Reason), ct)).ToHttp())
            .Produces<StoreStatusDto>()
            .ProducesValidationProblem()
            .WithName("PauseStore");

        MapSwitch(store, "resume", StoreSwitch.Resume, "ResumeStore");
        MapSwitch(store, "close-now", StoreSwitch.CloseNow, "CloseStoreNow");
        MapSwitch(store, "reopen", StoreSwitch.Reopen, "ReopenStore");

        var admin = api.MapGroup("/admin/sellers").WithTags("Backoffice").RequirePermission(SellersPermissions.Review);

        admin.MapGet("/", async (string? status, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ListSellersForReviewQuery(status), ct)).ToHttp())
            .Produces<IReadOnlyList<SellerReviewItemDto>>()
            .WithName("ListSellersForReview");

        admin.MapGet("/{id:guid}", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new GetSellerForReviewQuery(id), ct)).ToHttp())
            .Produces<SellerReviewDetailDto>()
            .WithName("GetSellerForReview");

        MapDecision(admin, "approve", ReviewAction.Approve, "ApproveSeller");
        MapDecision(admin, "request-changes", ReviewAction.RequestChanges, "RequestSellerChanges");
        MapDecision(admin, "reject", ReviewAction.Reject, "RejectSeller");
        MapDecision(admin, "suspend", ReviewAction.Suspend, "SuspendSeller");

        admin.MapGet("/{id:guid}/licenses/{licenseId:guid}/document", async (Guid id, Guid licenseId, IDispatcher dispatcher, IFileStorage files, HttpContext http, CancellationToken ct) =>
            {
                var found = await dispatcher.Send(new GetLicenseDocumentQuery(id, licenseId), ct);
                return found.IsFailure ? ResultExtensions.Problem(found.Error) : await Files.ServeAsync(files, found.Value.Key, ct, context: http);
            })
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetSellerLicenseDocumentForReview");

        admin.MapPost("/{id:guid}/licenses/{licenseId:guid}/approve", async (Guid id, Guid licenseId, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ReviewLicenseCommand(id, licenseId, true, null), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("ApproveSellerLicense");

        admin.MapPost("/{id:guid}/licenses/{licenseId:guid}/reject", async (Guid id, Guid licenseId, ReasonRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ReviewLicenseCommand(id, licenseId, false, body.Reason), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .WithName("RejectSellerLicense");

        api.MapGet("/public/sellers", async (string? city, string? state, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ListPublicSellersQuery(city, state), ct)).ToHttp())
            .WithTags("Public")
            .AllowAnonymous()
            .RequireRateLimiting(WebComposition.PublicRateLimit)
            .Produces<IReadOnlyList<PublicSellerCardDto>>()
            .CacheOutput(PublicCache.Short)
            .WithName("ListPublicSellers");

        api.MapGet("/public/sellers/{slug}", async (string slug, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new GetPublicSellerQuery(slug), ct)).ToHttp())
            .WithTags("Public")
            .AllowAnonymous()
            .RequireRateLimiting(WebComposition.PublicRateLimit)
            .Produces<PublicSellerDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .CacheOutput(PublicCache.Short)
            .WithName("GetPublicSeller");
    }

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<SellersDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }

    private static void MapBrandImage(RouteGroupBuilder store, string path, StoreImageSlot slot, string uploadName, string deleteName)
    {
        store.MapPut($"/{path}", async (IFormFile file, IDispatcher dispatcher, CancellationToken ct) =>
            {
                var bytes = await Files.ReadAsync(file, FileKinds.MaxImageBytes, ct);
                return bytes.IsFailure ? ResultExtensions.Problem(bytes.Error) : (await dispatcher.Send(new UploadSellerImageCommand(slot, bytes.Value), ct)).ToHttp();
            })
            .DisableAntiforgery()
            .Accepts<IFormFile>("multipart/form-data")
            .Produces<SellerProfileDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName(uploadName);

        store.MapDelete($"/{path}", async (IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new RemoveSellerImageCommand(slot), ct)).ToHttp())
            .Produces<SellerProfileDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName(deleteName);
    }

    private static void MapSwitch(RouteGroupBuilder store, string path, StoreSwitch action, string name) =>
        store.MapPost($"/{path}", async (ReasonRequest? body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new SwitchStoreCommand(action, null, body?.Reason), ct)).ToHttp())
            .Produces<StoreStatusDto>()
            .WithName(name);

    private static void MapDecision(RouteGroupBuilder admin, string path, ReviewAction action, string name) =>
        admin.MapPost($"/{{id:guid}}/{path}", async (Guid id, ReasonRequest? body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new DecideSellerCommand(id, action, body?.Reason), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName(name);
}

public sealed record CreateSellerRequest(string Cnpj);

public sealed record PayoutRequest(string PixKey);

public sealed record RoleRequest(string Role);

public sealed record InviteRequest(string Phone, string Role);

public sealed record ReasonRequest(string? Reason);

public sealed record PauseRequest(int Minutes, string? Reason);
