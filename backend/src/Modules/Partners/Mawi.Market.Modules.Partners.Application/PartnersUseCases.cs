using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Partners.Contracts;
using Mawi.Market.Modules.Partners.Domain;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace Mawi.Market.Modules.Partners.Application;

public sealed class PartnersOptions
{
    public const string Section = "Partners";

    public bool AllowHttpLocalhost { get; set; } = true;

    public bool AllowLoopbackWebhooks { get; set; } = true;

    public bool WebhookWorkerEnabled { get; set; } = true;

    public int WebhookTimeoutSeconds { get; set; } = 10;

    public int AccessTokenMinutes { get; set; } = PartnerToken.AccessLifetimeMinutes;

    public int RefreshTokenDays { get; set; } = PartnerToken.RefreshLifetimeDays;

    public int RateLimitPerAppPerMinute { get; set; } = 600;

    public int RateLimitPerStorePerMinute { get; set; } = 120;
}

/// <summary>Identidade da requisição autenticada via token de parceiro em <c>/api/v1/partners/v1/*</c>.</summary>
public sealed record PartnerPrincipal(Guid ApplicationId, string ApplicationName, Guid ConnectionId, Guid SellerId, IReadOnlyList<string> Scopes)
{
    public bool HasScope(string scope) => Scopes.Contains(scope, StringComparer.Ordinal);
}

public interface IPartnerContext
{
    PartnerPrincipal? Current { get; }

    PartnerPrincipal Require();
}

public interface IPartnerContextSetter
{
    void Set(PartnerPrincipal principal);
}

public sealed record WebhookSendResult(bool Succeeded, int? HttpStatus, int DurationMs, string? ResponseSnippet, string? ErrorMessage);

public interface IWebhookSender
{
    Task<WebhookSendResult> SendAsync(
        string targetUrl,
        string eventType,
        Guid deliveryId,
        long timestampSeconds,
        string signatureHeader,
        string rawBody,
        CancellationToken cancellationToken);
}

public interface IPartnersStore
{
    Task<IReadOnlyList<PartnerApplication>> ListApplicationsAsync(CancellationToken cancellationToken);

    Task<PartnerApplication?> GetApplicationAsync(Guid id, CancellationToken cancellationToken);

    Task<PartnerApplication?> FindApplicationByClientIdAsync(string clientId, CancellationToken cancellationToken);

    Task<bool> SlugExistsAsync(string slug, Guid? excludeId, CancellationToken cancellationToken);

    Task<StoreConnection?> FindConnectionAsync(Guid applicationId, Guid sellerId, CancellationToken cancellationToken);

    Task<StoreConnection?> GetSellerConnectionAsync(Guid connectionId, CancellationToken cancellationToken);

    Task<IReadOnlyList<StoreConnection>> ListSellerConnectionsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<(StoreConnection Connection, PartnerApplication App)>> ListActiveConnectionsForSellerAsync(Guid sellerId, CancellationToken cancellationToken);

    Task<OAuthAuthorizationCode?> FindAuthorizationCodeByHashAsync(string codeHash, CancellationToken cancellationToken);

    Task<PartnerToken?> FindTokenByAccessHashAsync(string accessHash, CancellationToken cancellationToken);

    Task<PartnerToken?> FindTokenByRefreshHashAsync(string refreshHash, CancellationToken cancellationToken);

    Task<IReadOnlyList<PartnerToken>> ListActiveTokensForConnectionAsync(Guid connectionId, CancellationToken cancellationToken);

    Task<IReadOnlyList<WebhookDelivery>> ListSellerWebhookDeliveriesAsync(int take, CancellationToken cancellationToken);

    Task<IReadOnlyList<WebhookDelivery>> ListAdminWebhookDeliveriesAsync(Guid? sellerId, Guid? applicationId, int take, CancellationToken cancellationToken);

    Task<WebhookDelivery?> GetSellerWebhookDeliveryAsync(Guid deliveryId, CancellationToken cancellationToken);

    Task<IReadOnlyList<WebhookDelivery>> ListPendingWebhooksDueAsync(DateTimeOffset now, int take, CancellationToken cancellationToken);

    Task<IReadOnlyList<WebhookDelivery>> ListPendingWebhooksForConnectionAsync(Guid connectionId, CancellationToken cancellationToken);

    Task<HashSet<Guid>> FindFailedOrderWebhookIdsAsync(Guid sellerId, IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken);

    void Add(PartnerApplication app);

    void Add(StoreConnection connection);

    void Add(OAuthAuthorizationCode code);

    void Add(PartnerToken token);

    void Add(WebhookDelivery delivery);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

// ---------- DTOs ----------

public sealed record PartnerAppDto(
    Guid Id,
    string Name,
    string Slug,
    string? Description,
    string ClientId,
    IReadOnlyList<string> RedirectUris,
    IReadOnlyList<string> AllowedScopes,
    string? WebhookUrl,
    bool Active,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record PartnerAppCreatedDto(
    PartnerAppDto Application,
    string ClientSecret,
    string WebhookSecret);

public sealed record PartnerRotatedSecretDto(Guid ApplicationId, string ClientId, string ClientSecret);

public sealed record PartnerRotatedWebhookSecretDto(Guid ApplicationId, string WebhookSecret, DateTimeOffset? PreviousValidUntil);

public sealed record OAuthConsentPreviewDto(
    Guid ApplicationId,
    string ApplicationName,
    string? ApplicationDescription,
    string ClientId,
    string RedirectUri,
    IReadOnlyList<string> Scopes,
    string? State,
    bool AlreadyConnected);

public sealed record OAuthAuthorizeResultDto(string Code, string RedirectUrl);

public sealed record OAuthTokenResponseDto(
    string AccessToken,
    string TokenType,
    int ExpiresIn,
    string RefreshToken,
    string Scope,
    Guid SellerId);

public sealed record StoreConnectionDto(
    Guid Id,
    Guid ApplicationId,
    string ApplicationName,
    string ApplicationSlug,
    IReadOnlyList<string> GrantedScopes,
    string Status,
    DateTimeOffset ConnectedAt,
    DateTimeOffset? RevokedAt);

public sealed record WebhookAttemptDto(
    int AttemptNumber,
    DateTimeOffset AttemptedAt,
    int? HttpStatus,
    int DurationMs,
    string? ResponseSnippet,
    string? ErrorMessage,
    bool Succeeded);

public sealed record WebhookDeliveryDto(
    Guid Id,
    Guid ApplicationId,
    string ApplicationName,
    Guid SellerId,
    string EventType,
    Guid EventId,
    Guid? ReferenceOrderId,
    string TargetUrl,
    string Status,
    int AttemptCount,
    int MaxAttempts,
    int? LastHttpStatus,
    string? LastError,
    DateTimeOffset CreatedAt,
    DateTimeOffset? NextAttemptAt,
    DateTimeOffset? DeliveredAt,
    IReadOnlyList<WebhookAttemptDto> Attempts);

public sealed record WebhookDispatchSummaryDto(int Processed, int Delivered, int Failed);

internal static class PartnerMap
{
    public static PartnerAppDto App(PartnerApplication a) => new(
        a.Id, a.Name, a.Slug, a.Description, a.ClientId,
        a.RedirectUris.ToList(), a.AllowedScopes.ToList(),
        a.WebhookUrl, a.Active, a.CreatedAt, a.UpdatedAt);

    public static StoreConnectionDto Connection(StoreConnection c, PartnerApplication? app) => new(
        c.Id,
        c.ApplicationId,
        app?.Name ?? c.ApplicationId.ToString(),
        app?.Slug ?? string.Empty,
        c.GrantedScopes.ToList(),
        c.Status == StoreConnectionStatus.Active ? "active" : "revoked",
        c.ConnectedAt,
        c.RevokedAt);

    public static WebhookDeliveryDto Delivery(WebhookDelivery d, string appName) => new(
        d.Id,
        d.ApplicationId,
        appName,
        d.SellerId,
        d.EventType,
        d.EventId,
        d.ReferenceOrderId,
        d.TargetUrl,
        d.Status.ToString().ToLowerInvariant(),
        d.AttemptCount,
        d.MaxAttempts,
        d.LastHttpStatus,
        d.LastError,
        d.CreatedAt,
        d.NextAttemptAt,
        d.DeliveredAt,
        d.Attempts.Select(a => new WebhookAttemptDto(a.AttemptNumber, a.AttemptedAt, a.HttpStatus, a.DurationMs, a.ResponseSnippet, a.ErrorMessage, a.Succeeded)).ToList());

    public static string BuildRedirectUrl(string baseUri, string code, string? state)
    {
        var sep = baseUri.Contains('?', StringComparison.Ordinal) ? "&" : "?";
        var url = $"{baseUri}{sep}code={Uri.EscapeDataString(code)}";
        if (!string.IsNullOrWhiteSpace(state))
        {
            url += $"&state={Uri.EscapeDataString(state)}";
        }

        return url;
    }

    public static IReadOnlyList<string> ParseScopeParam(string? scope) =>
        string.IsNullOrWhiteSpace(scope)
            ? []
            : scope.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

// ---------- Backoffice: Aplicações Parceiras ----------

public sealed record ListPartnerAppsQuery : IQuery<IReadOnlyList<PartnerAppDto>>;

internal sealed class ListPartnerAppsHandler(IPartnersStore store)
    : IQueryHandler<ListPartnerAppsQuery, IReadOnlyList<PartnerAppDto>>
{
    public async Task<Result<IReadOnlyList<PartnerAppDto>>> Handle(ListPartnerAppsQuery request, CancellationToken cancellationToken) =>
        (await store.ListApplicationsAsync(cancellationToken)).Select(PartnerMap.App).ToList();
}

public sealed record CreatePartnerAppCommand(
    string Name,
    string Slug,
    string? Description,
    IReadOnlyList<string> RedirectUris,
    IReadOnlyList<string> AllowedScopes,
    string? WebhookUrl) : ICommand<PartnerAppCreatedDto>;

internal sealed class CreatePartnerAppHandler(
    IPartnersStore store,
    PartnersOptions options,
    IAuditTrail audit,
    IClock clock)
    : ICommandHandler<CreatePartnerAppCommand, PartnerAppCreatedDto>
{
    public async Task<Result<PartnerAppCreatedDto>> Handle(CreatePartnerAppCommand request, CancellationToken cancellationToken)
    {
        var slug = (request.Slug ?? string.Empty).Trim().ToLowerInvariant();
        if (await store.SlugExistsAsync(slug, null, cancellationToken))
        {
            return PartnersErrors.SlugExists;
        }

        var created = PartnerApplication.Create(
            request.Name,
            slug,
            request.Description,
            request.RedirectUris,
            request.AllowedScopes,
            request.WebhookUrl,
            options.AllowHttpLocalhost,
            clock.UtcNow);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var (app, plainSecret, plainWebhookSecret) = created.Value;
        store.Add(app);
        audit.Record(new AuditChange(
            null,
            "partner_application",
            app.Id,
            "partner_app.created",
            null,
            new Dictionary<string, string?>
            {
                ["name"] = app.Name,
                ["slug"] = app.Slug,
                ["clientId"] = app.ClientId,
                ["scopes"] = string.Join(' ', app.AllowedScopes),
            }));
        await store.SaveChangesAsync(cancellationToken);

        return new PartnerAppCreatedDto(PartnerMap.App(app), plainSecret, plainWebhookSecret);
    }
}

public sealed record UpdatePartnerAppCommand(
    Guid ApplicationId,
    string Name,
    string? Description,
    IReadOnlyList<string> RedirectUris,
    IReadOnlyList<string> AllowedScopes,
    string? WebhookUrl,
    bool Active) : ICommand<PartnerAppDto>;

internal sealed class UpdatePartnerAppHandler(
    IPartnersStore store,
    PartnersOptions options,
    IAuditTrail audit,
    IClock clock)
    : ICommandHandler<UpdatePartnerAppCommand, PartnerAppDto>
{
    public async Task<Result<PartnerAppDto>> Handle(UpdatePartnerAppCommand request, CancellationToken cancellationToken)
    {
        var app = await store.GetApplicationAsync(request.ApplicationId, cancellationToken);
        if (app is null)
        {
            return PartnersErrors.ApplicationNotFound;
        }

        var beforeActive = app.Active;
        var updated = app.Update(
            request.Name,
            request.Description,
            request.RedirectUris,
            request.AllowedScopes,
            request.WebhookUrl,
            request.Active,
            options.AllowHttpLocalhost,
            clock.UtcNow);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        audit.Record(new AuditChange(
            null,
            "partner_application",
            app.Id,
            "partner_app.updated",
            new Dictionary<string, string?> { ["active"] = beforeActive.ToString() },
            new Dictionary<string, string?> { ["active"] = app.Active.ToString(), ["webhookUrl"] = app.WebhookUrl }));
        await store.SaveChangesAsync(cancellationToken);

        return PartnerMap.App(app);
    }
}

public sealed record RotatePartnerClientSecretCommand(Guid ApplicationId) : ICommand<PartnerRotatedSecretDto>;

internal sealed class RotatePartnerClientSecretHandler(
    IPartnersStore store,
    IAuditTrail audit,
    IClock clock)
    : ICommandHandler<RotatePartnerClientSecretCommand, PartnerRotatedSecretDto>
{
    public async Task<Result<PartnerRotatedSecretDto>> Handle(RotatePartnerClientSecretCommand request, CancellationToken cancellationToken)
    {
        var app = await store.GetApplicationAsync(request.ApplicationId, cancellationToken);
        if (app is null)
        {
            return PartnersErrors.ApplicationNotFound;
        }

        var plain = app.RotateClientSecret(clock.UtcNow);
        audit.Record(new AuditChange(null, "partner_application", app.Id, "partner_app.client_secret_rotated"));
        await store.SaveChangesAsync(cancellationToken);
        return new PartnerRotatedSecretDto(app.Id, app.ClientId, plain);
    }
}

public sealed record RotatePartnerWebhookSecretCommand(Guid ApplicationId) : ICommand<PartnerRotatedWebhookSecretDto>;

internal sealed class RotatePartnerWebhookSecretHandler(
    IPartnersStore store,
    IAuditTrail audit,
    IClock clock)
    : ICommandHandler<RotatePartnerWebhookSecretCommand, PartnerRotatedWebhookSecretDto>
{
    public async Task<Result<PartnerRotatedWebhookSecretDto>> Handle(RotatePartnerWebhookSecretCommand request, CancellationToken cancellationToken)
    {
        var app = await store.GetApplicationAsync(request.ApplicationId, cancellationToken);
        if (app is null)
        {
            return PartnersErrors.ApplicationNotFound;
        }

        var plain = app.RotateWebhookSecret(clock.UtcNow);
        audit.Record(new AuditChange(null, "partner_application", app.Id, "partner_app.webhook_secret_rotated"));
        await store.SaveChangesAsync(cancellationToken);
        return new PartnerRotatedWebhookSecretDto(app.Id, plain, app.PreviousWebhookSecretExpiresAt);
    }
}

// ---------- Portal do Parceiro: Consentimento OAuth e Vínculos ----------

public sealed record PreviewOAuthConsentQuery(
    string ClientId,
    string RedirectUri,
    string? Scope,
    string? State,
    string? CodeChallenge,
    string? CodeChallengeMethod) : IQuery<OAuthConsentPreviewDto>;

internal sealed class PreviewOAuthConsentHandler(
    IPartnersStore store,
    ISellerContext sellerContext,
    ICurrentUser user,
    ISellerDirectory sellers)
    : IQueryHandler<PreviewOAuthConsentQuery, OAuthConsentPreviewDto>
{
    public async Task<Result<OAuthConsentPreviewDto>> Handle(PreviewOAuthConsentQuery request, CancellationToken cancellationToken)
    {
        var sellerId = sellerContext.RequireSellerId();
        if (user.UserId is not { } accountId || !await sellers.CanEditStoreAsync(sellerId, accountId, cancellationToken))
        {
            return PartnersErrors.RoleForbidden;
        }

        var app = await store.FindApplicationByClientIdAsync(request.ClientId?.Trim() ?? string.Empty, cancellationToken);
        if (app is null)
        {
            return PartnersErrors.ApplicationNotFound;
        }

        if (!app.Active)
        {
            return PartnersErrors.ApplicationInactive;
        }

        if (string.IsNullOrWhiteSpace(request.RedirectUri) || !app.HasRedirectUri(request.RedirectUri))
        {
            return PartnersErrors.RedirectUriMismatch;
        }

        if (!string.Equals(request.CodeChallengeMethod, "S256", StringComparison.Ordinal) || !PartnerCrypto.IsValidCodeChallenge(request.CodeChallenge))
        {
            return PartnersErrors.PkceRequired;
        }

        var scopes = app.ResolveRequestedScopes(PartnerMap.ParseScopeParam(request.Scope));
        if (scopes.IsFailure)
        {
            return scopes.Error;
        }

        var existing = await store.FindConnectionAsync(app.Id, sellerId, cancellationToken);
        return new OAuthConsentPreviewDto(
            app.Id,
            app.Name,
            app.Description,
            app.ClientId,
            request.RedirectUri.Trim(),
            scopes.Value,
            request.State,
            existing is { Status: StoreConnectionStatus.Active });
    }
}

public sealed record AuthorizeOAuthCommand(
    string ClientId,
    string RedirectUri,
    string? Scope,
    string? State,
    string CodeChallenge,
    string CodeChallengeMethod) : ICommand<OAuthAuthorizeResultDto>;

internal sealed class AuthorizeOAuthHandler(
    IPartnersStore store,
    ISellerContext sellerContext,
    ICurrentUser user,
    ISellerDirectory sellers,
    IAuditTrail audit,
    IClock clock)
    : ICommandHandler<AuthorizeOAuthCommand, OAuthAuthorizeResultDto>
{
    public async Task<Result<OAuthAuthorizeResultDto>> Handle(AuthorizeOAuthCommand request, CancellationToken cancellationToken)
    {
        var sellerId = sellerContext.RequireSellerId();
        if (user.UserId is not { } accountId || !await sellers.CanEditStoreAsync(sellerId, accountId, cancellationToken))
        {
            return PartnersErrors.RoleForbidden;
        }

        var app = await store.FindApplicationByClientIdAsync(request.ClientId?.Trim() ?? string.Empty, cancellationToken);
        if (app is null)
        {
            return PartnersErrors.ApplicationNotFound;
        }

        if (!app.Active)
        {
            return PartnersErrors.ApplicationInactive;
        }

        if (string.IsNullOrWhiteSpace(request.RedirectUri) || !app.HasRedirectUri(request.RedirectUri))
        {
            return PartnersErrors.RedirectUriMismatch;
        }

        if (!string.Equals(request.CodeChallengeMethod, "S256", StringComparison.Ordinal) || !PartnerCrypto.IsValidCodeChallenge(request.CodeChallenge))
        {
            return PartnersErrors.PkceRequired;
        }

        var scopes = app.ResolveRequestedScopes(PartnerMap.ParseScopeParam(request.Scope));
        if (scopes.IsFailure)
        {
            return scopes.Error;
        }

        var now = clock.UtcNow;
        var (codeEntity, plainCode) = OAuthAuthorizationCode.Issue(
            app.Id,
            sellerId,
            accountId,
            request.RedirectUri.Trim(),
            scopes.Value,
            request.CodeChallenge.Trim(),
            now);
        store.Add(codeEntity);

        audit.Record(new AuditChange(
            sellerId,
            "partner_oauth",
            app.Id,
            "partner_oauth.consent_granted",
            null,
            new Dictionary<string, string?>
            {
                ["application"] = app.Name,
                ["scopes"] = string.Join(' ', scopes.Value),
            }));

        await store.SaveChangesAsync(cancellationToken);
        return new OAuthAuthorizeResultDto(plainCode, PartnerMap.BuildRedirectUrl(request.RedirectUri.Trim(), plainCode, request.State));
    }
}

public sealed record ListSellerConnectionsQuery : IQuery<IReadOnlyList<StoreConnectionDto>>;

internal sealed class ListSellerConnectionsHandler(IPartnersStore store)
    : IQueryHandler<ListSellerConnectionsQuery, IReadOnlyList<StoreConnectionDto>>
{
    public async Task<Result<IReadOnlyList<StoreConnectionDto>>> Handle(ListSellerConnectionsQuery request, CancellationToken cancellationToken)
    {
        var connections = await store.ListSellerConnectionsAsync(cancellationToken);
        var apps = (await store.ListApplicationsAsync(cancellationToken)).ToDictionary(a => a.Id);
        return connections
            .OrderByDescending(c => c.ConnectedAt)
            .Select(c => PartnerMap.Connection(c, apps.TryGetValue(c.ApplicationId, out var a) ? a : null))
            .ToList();
    }
}

public sealed record RevokeSellerConnectionCommand(Guid ConnectionId) : ICommand;

internal sealed class RevokeSellerConnectionHandler(
    IPartnersStore store,
    ISellerContext sellerContext,
    ICurrentUser user,
    ISellerDirectory sellers,
    IAuditTrail audit,
    IClock clock,
    ILogger<RevokeSellerConnectionHandler> logger)
    : ICommandHandler<RevokeSellerConnectionCommand>
{
    public async Task<Result> Handle(RevokeSellerConnectionCommand request, CancellationToken cancellationToken)
    {
        var sellerId = sellerContext.RequireSellerId();
        if (user.UserId is not { } accountId || !await sellers.CanEditStoreAsync(sellerId, accountId, cancellationToken))
        {
            return PartnersErrors.RoleForbidden;
        }

        var connection = await store.GetSellerConnectionAsync(request.ConnectionId, cancellationToken);
        if (connection is null)
        {
            return PartnersErrors.ConnectionNotFound;
        }

        var now = clock.UtcNow;
        connection.Revoke(accountId, now);

        var tokens = await store.ListActiveTokensForConnectionAsync(connection.Id, cancellationToken);
        foreach (var token in tokens)
        {
            token.Revoke(now);
        }

        var pending = await store.ListPendingWebhooksForConnectionAsync(connection.Id, cancellationToken);
        foreach (var delivery in pending)
        {
            delivery.Cancel();
        }

        audit.Record(new AuditChange(
            sellerId,
            "partner_connection",
            connection.Id,
            "partner_connection.revoked",
            new Dictionary<string, string?> { ["status"] = "active" },
            new Dictionary<string, string?> { ["status"] = "revoked", ["tokensRevoked"] = tokens.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) }));

        await store.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Integração revogada: {ConnectionId} na loja {SellerId} ({Tokens} tokens, {Webhooks} webhooks cancelados)", connection.Id, sellerId, tokens.Count, pending.Count);
        return Result.Success();
    }
}

// ---------- OAuth Token & Revoke (chamado pelo integrador) ----------

public sealed record ExchangeOAuthTokenCommand(
    string GrantType,
    string ClientId,
    string ClientSecret,
    string? Code,
    string? RedirectUri,
    string? CodeVerifier,
    string? RefreshToken) : ICommand<OAuthTokenResponseDto>;

internal sealed class ExchangeOAuthTokenHandler(
    IPartnersStore store,
    ISellerContextSetter sellerScope,
    PartnersOptions options,
    IAuditTrail audit,
    IClock clock)
    : ICommandHandler<ExchangeOAuthTokenCommand, OAuthTokenResponseDto>
{
    public async Task<Result<OAuthTokenResponseDto>> Handle(ExchangeOAuthTokenCommand request, CancellationToken cancellationToken)
    {
        var app = await store.FindApplicationByClientIdAsync(request.ClientId?.Trim() ?? string.Empty, cancellationToken);
        if (app is null || !PartnerCrypto.VerifyClientSecret(request.ClientSecret ?? string.Empty, app.ClientSecretHash))
        {
            return PartnersErrors.InvalidClient;
        }

        if (!app.Active)
        {
            return PartnersErrors.ApplicationInactive;
        }

        var now = clock.UtcNow;
        var grant = (request.GrantType ?? string.Empty).Trim().ToLowerInvariant();
        if (grant == "authorization_code")
        {
            if (string.IsNullOrWhiteSpace(request.Code) || string.IsNullOrWhiteSpace(request.RedirectUri) || string.IsNullOrWhiteSpace(request.CodeVerifier))
            {
                return PartnersErrors.InvalidGrant;
            }

            var codeEntity = await store.FindAuthorizationCodeByHashAsync(PartnerCrypto.Sha256Hex(request.Code.Trim()), cancellationToken);
            if (codeEntity is null || codeEntity.ApplicationId != app.Id || !string.Equals(codeEntity.RedirectUri, request.RedirectUri.Trim(), StringComparison.Ordinal))
            {
                return PartnersErrors.InvalidGrant;
            }

            if (codeEntity.UsedAt is not null)
            {
                // RFC 6749 §10.5: reuso de código revoga tokens ativos da conexão por segurança.
                sellerScope.SetSeller(codeEntity.SellerId);
                var existingConn = await store.FindConnectionAsync(app.Id, codeEntity.SellerId, cancellationToken);
                if (existingConn is not null)
                {
                    foreach (var t in await store.ListActiveTokensForConnectionAsync(existingConn.Id, cancellationToken))
                    {
                        t.Revoke(now);
                    }

                    await store.SaveChangesAsync(cancellationToken);
                }

                return PartnersErrors.InvalidGrant;
            }

            if (codeEntity.IsExpired(now) || !PartnerCrypto.VerifyPkceS256(request.CodeVerifier.Trim(), codeEntity.CodeChallenge))
            {
                return PartnersErrors.InvalidGrant;
            }

            codeEntity.MarkUsed(now);
            sellerScope.SetSeller(codeEntity.SellerId);

            var connection = await store.FindConnectionAsync(app.Id, codeEntity.SellerId, cancellationToken);
            if (connection is null)
            {
                connection = StoreConnection.Create(app.Id, codeEntity.SellerId, codeEntity.Scopes, codeEntity.AccountId, now);
                store.Add(connection);
            }
            else
            {
                connection.UpdateConsent(codeEntity.Scopes, codeEntity.AccountId, now);
            }

            var (tokenEntity, plainAccess, plainRefresh) = PartnerToken.Issue(
                connection,
                codeEntity.Scopes,
                now,
                options.AccessTokenMinutes,
                options.RefreshTokenDays);
            store.Add(tokenEntity);

            audit.Record(new AuditChange(
                codeEntity.SellerId,
                "partner_connection",
                connection.Id,
                "partner_connection.activated",
                null,
                new Dictionary<string, string?> { ["application"] = app.Name, ["scopes"] = string.Join(' ', codeEntity.Scopes) }));

            await store.SaveChangesAsync(cancellationToken);
            return new OAuthTokenResponseDto(
                plainAccess,
                "Bearer",
                options.AccessTokenMinutes * 60,
                plainRefresh,
                string.Join(' ', codeEntity.Scopes),
                connection.SellerId);
        }

        if (grant == "refresh_token")
        {
            if (string.IsNullOrWhiteSpace(request.RefreshToken))
            {
                return PartnersErrors.InvalidGrant;
            }

            var existingToken = await store.FindTokenByRefreshHashAsync(PartnerCrypto.Sha256Hex(request.RefreshToken.Trim()), cancellationToken);
            if (existingToken is null || existingToken.ApplicationId != app.Id || !existingToken.IsRefreshValid(now))
            {
                return PartnersErrors.InvalidGrant;
            }

            sellerScope.SetSeller(existingToken.SellerId);
            var connection = await store.FindConnectionAsync(app.Id, existingToken.SellerId, cancellationToken);
            if (connection is null || connection.Status != StoreConnectionStatus.Active)
            {
                return PartnersErrors.InvalidGrant;
            }

            // Rotação de refresh_token a cada uso.
            existingToken.Revoke(now);
            var (newToken, plainAccess, plainRefresh) = PartnerToken.Issue(
                connection,
                existingToken.Scopes,
                now,
                options.AccessTokenMinutes,
                options.RefreshTokenDays);
            store.Add(newToken);
            await store.SaveChangesAsync(cancellationToken);

            return new OAuthTokenResponseDto(
                plainAccess,
                "Bearer",
                options.AccessTokenMinutes * 60,
                plainRefresh,
                string.Join(' ', newToken.Scopes),
                connection.SellerId);
        }

        return PartnersErrors.GrantTypeUnsupported;
    }
}

public sealed record RevokeOAuthTokenCommand(string ClientId, string ClientSecret, string Token) : ICommand;

internal sealed class RevokeOAuthTokenHandler(
    IPartnersStore store,
    ISellerContextSetter sellerScope,
    IClock clock)
    : ICommandHandler<RevokeOAuthTokenCommand>
{
    public async Task<Result> Handle(RevokeOAuthTokenCommand request, CancellationToken cancellationToken)
    {
        var app = await store.FindApplicationByClientIdAsync(request.ClientId?.Trim() ?? string.Empty, cancellationToken);
        if (app is null || !PartnerCrypto.VerifyClientSecret(request.ClientSecret ?? string.Empty, app.ClientSecretHash))
        {
            return PartnersErrors.InvalidClient;
        }

        if (string.IsNullOrWhiteSpace(request.Token))
        {
            return Result.Success();
        }

        var hash = PartnerCrypto.Sha256Hex(request.Token.Trim());
        var token = await store.FindTokenByAccessHashAsync(hash, cancellationToken)
            ?? await store.FindTokenByRefreshHashAsync(hash, cancellationToken);
        if (token is null || token.ApplicationId != app.Id)
        {
            return Result.Success();
        }

        sellerScope.SetSeller(token.SellerId);
        token.Revoke(clock.UtcNow);
        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
