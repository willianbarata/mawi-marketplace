using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Modules.Partners.Application;
using Mawi.Market.Modules.Partners.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Http;

namespace Mawi.Market.Modules.Partners.Infrastructure;

public static class PartnerTokenDefaults
{
    public const string Scheme = "PartnerToken";
    public const string Policy = "partner-api";
    public const string Prefix = "mpat_";
}

/// <summary>
/// Autentica chamadas da API de Parceiros (<c>/api/v1/partners/v1/*</c>) por token opaco com hash SHA-256,
/// populando <see cref="IPartnerContext"/> e travando <see cref="ISellerContext"/> na loja vinculada (RN-PRT-04, RN-INT-03).
/// </summary>
internal sealed class PartnerTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IPartnersStore store,
    IPartnerContextSetter partnerContext,
    ISellerContextSetter sellerScope,
    IClock clock)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(header) || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.Fail("Bearer token de parceiro ausente.");
        }

        var raw = header["Bearer ".Length..].Trim();
        if (!raw.StartsWith(PartnerTokenDefaults.Prefix, StringComparison.Ordinal))
        {
            return AuthenticateResult.Fail("Formato de token de parceiro inválido.");
        }

        var token = await store.FindTokenByAccessHashAsync(PartnerCrypto.Sha256Hex(raw), Context.RequestAborted);
        if (token is null || !token.IsAccessValid(clock.UtcNow))
        {
            return AuthenticateResult.Fail("Token de parceiro inválido, expirado ou revogado.");
        }

        var connection = await store.FindConnectionAsync(token.ApplicationId, token.SellerId, Context.RequestAborted);
        if (connection is null || connection.Status != StoreConnectionStatus.Active)
        {
            return AuthenticateResult.Fail("Vínculo da loja foi revogado.");
        }

        var app = await store.GetApplicationAsync(token.ApplicationId, Context.RequestAborted);
        if (app is null || !app.Active)
        {
            return AuthenticateResult.Fail("Aplicação parceira suspensa.");
        }

        var principalData = new PartnerPrincipal(app.Id, app.Name, connection.Id, connection.SellerId, token.Scopes);
        partnerContext.Set(principalData);
        sellerScope.SetSeller(connection.SellerId);

        var claims = new List<Claim>
        {
            new(MawiClaims.UserId, connection.Id.ToString()),
            new("partner_app", app.Id.ToString()),
            new("partner_seller", connection.SellerId.ToString()),
        };
        foreach (var scope in token.Scopes)
        {
            claims.Add(new Claim(MawiClaims.Scope, scope));
        }

        var identity = new ClaimsIdentity(claims, PartnerTokenDefaults.Scheme, MawiClaims.UserId, ClaimTypes.Role);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), PartnerTokenDefaults.Scheme);
        return AuthenticateResult.Success(ticket);
    }
}

/// <summary>Limite de taxa por aplicação e por loja nas rotas da API de Parceiros (RN-PRT-05).</summary>
internal sealed class PartnerRateLimiter(PartnersOptions options)
{
    private readonly PartitionedRateLimiter<string> _appLimiter = PartitionedRateLimiter.Create<string, string>(
        key => RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = Math.Max(10, options.RateLimitPerAppPerMinute),
            Window = TimeSpan.FromMinutes(1),
        }));

    private readonly PartitionedRateLimiter<string> _storeLimiter = PartitionedRateLimiter.Create<string, string>(
        key => RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = Math.Max(10, options.RateLimitPerStorePerMinute),
            Window = TimeSpan.FromMinutes(1),
        }));

    public bool TryAcquire(Guid applicationId, Guid sellerId)
    {
        using var appLease = _appLimiter.AttemptAcquire(applicationId.ToString("N"));
        if (!appLease.IsAcquired)
        {
            return false;
        }

        using var storeLease = _storeLimiter.AttemptAcquire($"{applicationId:N}:{sellerId:N}");
        return storeLease.IsAcquired;
    }
}

internal sealed class PartnerRateLimitFilter(PartnerRateLimiter limiter, IPartnerContext partner) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (partner.Current is { } p && !limiter.TryAcquire(p.ApplicationId, p.SellerId))
        {
            context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return ResultExtensions.Problem(Error.Failure("partners.rate_limited", "Limite de requisições da API de Parceiros atingido. Aguarde alguns segundos."));
        }

        return await next(context);
    }
}
