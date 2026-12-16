using Microsoft.AspNetCore.Authentication;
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
using Mawi.Market.Modules.Catalog.Contracts;
using Mawi.Market.Modules.Finance.Contracts;
using Mawi.Market.Modules.Ordering.Contracts;
using Mawi.Market.Modules.Partners.Application;
using Mawi.Market.Modules.Partners.Contracts;
using Mawi.Market.Modules.Partners.Infrastructure.Persistence;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Idempotency;
using Mawi.Market.Web.Modules;
using Mawi.Market.Web.Sellers;

namespace Mawi.Market.Modules.Partners.Infrastructure;

/// <summary>API de Parceiros: aplicações, OAuth 2.0 + PKCE por loja, escopos e webhooks assinados (SPEC-PRT-001).</summary>
public sealed class PartnersModule : IModule, IModuleMigrator
{
    public string Code => PartnersModuleInfo.Code;

    public bool IsCore => false;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<PartnersDbContext>(
            PartnersModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);

        var options = configuration.GetSection(PartnersOptions.Section).Get<PartnersOptions>() ?? new PartnersOptions();
        services.AddSingleton(options);
        services.AddSingleton<PartnerRateLimiter>();
        services.AddScoped<PartnerContext>();
        services.AddScoped<IPartnerContext>(sp => sp.GetRequiredService<PartnerContext>());
        services.AddScoped<IPartnerContextSetter>(sp => sp.GetRequiredService<PartnerContext>());
        services.AddScoped<IPartnersStore, PartnersStore>();
        services.AddScoped<IPartnerIntegrationGuard, PartnerIntegrationGuard>();
        services.AddScoped<WebhookEnqueuer>();

        services.AddHttpClient<IWebhookSender, HttpWebhookSender>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(Math.Clamp(options.WebhookTimeoutSeconds, 2, 30));
        });

        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, PartnerTokenAuthenticationHandler>(PartnerTokenDefaults.Scheme, null);

        services.AddAuthorization(auth =>
        {
            auth.AddPolicy(PartnerTokenDefaults.Policy, policy =>
                policy.AddAuthenticationSchemes(PartnerTokenDefaults.Scheme)
                    .RequireAuthenticatedUser());
        });

        services.AddHandlersFromAssembly(typeof(PartnersOptions).Assembly);

        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<PartnersDbContext>>();
            if (options.WebhookWorkerEnabled)
            {
                services.AddSingleton<IHostedService, WebhookDispatcherWorker>();
            }
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        // ---------- Backoffice: Aplicações Parceiras ----------
        var admin = api.MapGroup("/admin/partners").WithTags("BackofficePartners");

        admin.MapGet("/applications", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListPartnerAppsQuery(), ct)).ToHttp())
            .RequirePermission(PartnersPermissions.Manage)
            .Produces<IReadOnlyList<PartnerAppDto>>()
            .WithName("ListPartnerApplications");

        admin.MapPost("/applications", async (CreatePartnerAppBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new CreatePartnerAppCommand(body.Name, body.Slug, body.Description, body.RedirectUris, body.AllowedScopes, body.WebhookUrl), ct))
                .ToCreated(a => $"/api/v1/admin/partners/applications/{a.Application.Id}"))
            .RequirePermission(PartnersPermissions.Manage)
            .Produces<PartnerAppCreatedDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("CreatePartnerApplication");

        admin.MapPatch("/applications/{appId:guid}", async (Guid appId, UpdatePartnerAppBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new UpdatePartnerAppCommand(appId, body.Name, body.Description, body.RedirectUris, body.AllowedScopes, body.WebhookUrl, body.Active), ct)).ToHttp())
            .RequirePermission(PartnersPermissions.Manage)
            .Produces<PartnerAppDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("UpdatePartnerApplication");

        admin.MapPost("/applications/{appId:guid}/rotate-secret", async (Guid appId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new RotatePartnerClientSecretCommand(appId), ct)).ToHttp())
            .RequirePermission(PartnersPermissions.Manage)
            .Produces<PartnerRotatedSecretDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("RotatePartnerClientSecret");

        admin.MapPost("/applications/{appId:guid}/rotate-webhook-secret", async (Guid appId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new RotatePartnerWebhookSecretCommand(appId), ct)).ToHttp())
            .RequirePermission(PartnersPermissions.Manage)
            .Produces<PartnerRotatedWebhookSecretDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("RotatePartnerWebhookSecret");

        admin.MapGet("/webhooks", async (Guid? sellerId, Guid? applicationId, int? take, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListAdminWebhookDeliveriesQuery(sellerId, applicationId, take ?? 50), ct)).ToHttp())
            .RequirePermission(PartnersPermissions.Manage)
            .Produces<IReadOnlyList<WebhookDeliveryDto>>()
            .WithName("ListAdminPartnerWebhooks");

        admin.MapPost("/webhooks/process", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ProcessPendingWebhooksCommand(), ct)).ToHttp())
            .RequirePermission(PartnersPermissions.Manage)
            .Produces<WebhookDispatchSummaryDto>()
            .WithName("ProcessPartnerWebhooks");

        // ---------- Portal do Parceiro: OAuth Consent, Conexões e Webhooks ----------
        var seller = api.MapGroup("/seller/partners").WithTags("SellerPartners").RequireSeller();

        seller.MapGet("/oauth/preview", async (string clientId, string redirectUri, string? scope, string? state, string? codeChallenge, string? codeChallengeMethod, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new PreviewOAuthConsentQuery(clientId, redirectUri, scope, state, codeChallenge, codeChallengeMethod), ct)).ToHttp())
            .Produces<OAuthConsentPreviewDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("PreviewPartnerOAuthConsent");

        seller.MapPost("/oauth/authorize", async (AuthorizeOAuthBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new AuthorizeOAuthCommand(body.ClientId, body.RedirectUri, body.Scope, body.State, body.CodeChallenge, body.CodeChallengeMethod), ct)).ToHttp())
            .Produces<OAuthAuthorizeResultDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("AuthorizePartnerOAuth");

        seller.MapGet("/connections", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListSellerConnectionsQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<StoreConnectionDto>>()
            .WithName("ListSellerPartnerConnections");

        seller.MapDelete("/connections/{connectionId:guid}", async (Guid connectionId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new RevokeSellerConnectionCommand(connectionId), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("RevokeSellerPartnerConnection");

        seller.MapGet("/webhooks", async (int? take, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListSellerWebhookDeliveriesQuery(take ?? 50), ct)).ToHttp())
            .Produces<IReadOnlyList<WebhookDeliveryDto>>()
            .WithName("ListSellerPartnerWebhooks");

        seller.MapPost("/webhooks/{deliveryId:guid}/retry", async (Guid deliveryId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new RetrySellerWebhookCommand(deliveryId), ct)).ToHttp())
            .Produces<WebhookDeliveryDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("RetrySellerPartnerWebhook");

        // ---------- OAuth Token / Revoke (chamado pelo integrador) ----------
        var oauth = api.MapGroup("/partners/oauth").WithTags("PartnersOAuth").AllowAnonymous();

        oauth.MapPost("/token", async (OAuthTokenBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ExchangeOAuthTokenCommand(body.GrantType, body.ClientId, body.ClientSecret, body.Code, body.RedirectUri, body.CodeVerifier, body.RefreshToken), ct)).ToHttp())
            .Produces<OAuthTokenResponseDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("ExchangePartnerOAuthToken");

        oauth.MapPost("/revoke", async (OAuthRevokeBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new RevokeOAuthTokenCommand(body.ClientId, body.ClientSecret, body.Token), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("RevokePartnerOAuthToken");

        // ---------- API de Parceiros v1 (/api/v1/partners/v1/*) ----------
        var v1 = api.MapGroup("/partners/v1")
            .WithTags("PartnersApi")
            .RequireAuthorization(PartnerTokenDefaults.Policy)
            .AddEndpointFilter<PartnerRateLimitFilter>();

        v1.MapGet("/catalog/products", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new PartnerListProductsQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<PartnerProductSnapshot>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("PartnerListProducts");

        v1.MapPost("/catalog/products/upsert", async (PartnerProductUpsertInput body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new PartnerUpsertProductCommand(body), ct)).ToHttp())
            .WithIdempotency()
            .Produces<PartnerProductSnapshot>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("PartnerUpsertProduct");

        v1.MapPatch("/catalog/stock", async (PartnerStockBatchBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new PartnerUpdateStockBatchCommand(body.Items), ct)).ToHttp())
            .WithIdempotency()
            .Produces<PartnerStockBatchResult>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("PartnerUpdateStock");

        v1.MapGet("/orders", async (bool? activeOnly, int? days, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new PartnerListOrdersQuery(activeOnly ?? true, days ?? 30), ct)).ToHttp())
            .Produces<IReadOnlyList<PartnerOrderSnapshot>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("PartnerListOrders");

        v1.MapGet("/orders/{orderId:guid}", async (Guid orderId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new PartnerGetOrderQuery(orderId), ct)).ToHttp())
            .Produces<PartnerOrderSnapshot>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("PartnerGetOrder");

        v1.MapPost("/orders/{orderId:guid}/accept", async (Guid orderId, PartnerAcceptOrderBody? body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new PartnerAcceptOrderCommand(orderId, body?.PrepMinutes), ct)).ToHttp())
            .WithIdempotency()
            .Produces<PartnerOrderSnapshot>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("PartnerAcceptOrder");

        v1.MapPost("/orders/{orderId:guid}/reject", async (Guid orderId, PartnerRejectOrderBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new PartnerRejectOrderCommand(orderId, body.Reason), ct)).ToHttp())
            .WithIdempotency()
            .Produces<PartnerOrderSnapshot>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("PartnerRejectOrder");

        v1.MapPost("/orders/{orderId:guid}/status", async (Guid orderId, PartnerAdvanceOrderStatusBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new PartnerAdvanceOrderStatusCommand(orderId, body.Status, body.PickupCode), ct)).ToHttp())
            .WithIdempotency()
            .Produces<PartnerOrderSnapshot>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("PartnerAdvanceOrderStatus");

        v1.MapPut("/orders/{orderId:guid}/fiscal-key", async (Guid orderId, PartnerFiscalKeyBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new PartnerSetFiscalKeyCommand(orderId, body.FiscalKey), ct)).ToHttp())
            .WithIdempotency()
            .Produces<PartnerOrderSnapshot>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("PartnerSetOrderFiscalKey");

        v1.MapGet("/store/status", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new PartnerGetStoreStatusQuery(), ct)).ToHttp())
            .Produces<StoreStatusRef>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("PartnerGetStoreStatus");

        v1.MapPost("/store/status", async (PartnerSetStoreStatusBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new PartnerSetStoreStatusCommand(body.Action, body.PauseMinutes, body.Reason), ct)).ToHttp())
            .WithIdempotency()
            .Produces<StoreStatusRef>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("PartnerSetStoreStatus");

        v1.MapGet("/finance/statement", async (string? month, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new PartnerGetFinanceStatementQuery(month), ct)).ToHttp())
            .Produces<PartnerFinanceStatementSnapshot>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("PartnerGetFinanceStatement");
    }

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        await services.GetRequiredService<PartnersDbContext>().Database.MigrateAsync(cancellationToken);
}

public sealed record CreatePartnerAppBody(
    string Name,
    string Slug,
    string? Description,
    IReadOnlyList<string> RedirectUris,
    IReadOnlyList<string> AllowedScopes,
    string? WebhookUrl);

public sealed record UpdatePartnerAppBody(
    string Name,
    string? Description,
    IReadOnlyList<string> RedirectUris,
    IReadOnlyList<string> AllowedScopes,
    string? WebhookUrl,
    bool Active);

public sealed record AuthorizeOAuthBody(
    string ClientId,
    string RedirectUri,
    string? Scope,
    string? State,
    string CodeChallenge,
    string CodeChallengeMethod);

public sealed record OAuthTokenBody(
    string GrantType,
    string ClientId,
    string ClientSecret,
    string? Code,
    string? RedirectUri,
    string? CodeVerifier,
    string? RefreshToken);

public sealed record OAuthRevokeBody(string ClientId, string ClientSecret, string Token);

public sealed record PartnerStockBatchBody(IReadOnlyList<PartnerStockUpdateItem> Items);

public sealed record PartnerAcceptOrderBody(int? PrepMinutes);

public sealed record PartnerRejectOrderBody(string Reason);

public sealed record PartnerAdvanceOrderStatusBody(string Status, string? PickupCode);

public sealed record PartnerFiscalKeyBody(string FiscalKey);

public sealed record PartnerSetStoreStatusBody(string Action, int? PauseMinutes, string? Reason);
