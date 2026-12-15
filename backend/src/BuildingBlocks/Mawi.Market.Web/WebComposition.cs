using System.Net;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Mawi.Market.Application;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Infrastructure;
using Mawi.Market.Infrastructure.Idempotency;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Infrastructure.Storage;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Idempotency;
using Mawi.Market.Web.Modules;
using Mawi.Market.Web.Realtime;
using Mawi.Market.Web.Sellers;
using StackExchange.Redis;

namespace Mawi.Market.Web;

/// <summary>Composição padrão da API: um único ponto que todo host (API, testes) usa.</summary>
public static class WebComposition
{
    public const string ApiPrefix = "/api/v1";
    public const string PublicRateLimit = "public";

    public static IServiceCollection AddMarketWeb(this IServiceCollection services, IConfiguration configuration, IReadOnlyList<IModule> modules)
    {
        services.AddMarketApplication();
        services.AddMarketInfrastructure();

        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.Section));
        services.AddFileStorage(configuration);
        services.AddPublicCache(configuration);

        services.AddHttpContextAccessor();

        // IP e porta do cliente atrás do proxy/CDN (CA-AUD-05): só os proxies configurados são confiáveis.
        services.AddOptions<ForwardedHeadersOptions>().Configure<IConfiguration>((options, config) =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            foreach (var proxy in config.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [])
            {
                options.KnownProxies.Add(IPAddress.Parse(proxy));
            }

            foreach (var network in config.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [])
            {
                var parts = network.Split('/');
                options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.Parse(parts[0]), int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture)));
            }
        });
        services.AddScoped<ICurrentUser, CurrentUser>();

        services.AddProblemDetails();
        services.AddExceptionHandler<GlobalExceptionHandler>();

        // JWT (emitido pelo módulo identity — F1). Opções lidas na resolução, para respeitar overrides (testes, cofre).
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.Section));
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((options, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;
                if (Encoding.UTF8.GetByteCount(jwt.SigningKey) < 32)
                {
                    throw new InvalidOperationException("Jwt:SigningKey deve ter pelo menos 32 bytes.");
                }

                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt.Issuer,
                    ValidAudience = jwt.Audience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                    ValidateIssuerSigningKey = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = MawiClaims.UserId,
                };
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        var token = context.Request.Query["access_token"];
                        if (!string.IsNullOrEmpty(token) && context.HttpContext.Request.Path.StartsWithSegments(MarketHub.Path))
                        {
                            context.Token = token;
                        }

                        return Task.CompletedTask;
                    },
                };
            });
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddSingleton<IAuthorizationHandler, PermissionHandler>();
        services.AddAuthorization(options =>
            options.AddPolicy(PlatformAdmin.Policy, p => p
                .RequireAuthenticatedUser()
                .RequireClaim(MawiClaims.Scope, PlatformAdmin.Scope)
                .RequireClaim(MawiClaims.AuthenticationMethod, MawiClaims.MfaAuthenticationMethod)));
        services.AddMemoryCache();

        // Idempotência (schema "infra").
        services.AddDbContext<IdempotencyDbContext>((sp, o) => o
            .UseNpgsql(
                ModuleDbContextRegistration.WithPoolLimit(sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString),
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", IdempotencyDbContext.Schema))
            .UseSnakeCaseNamingConvention());
        services.AddScoped<IIdempotencyStore, IdempotencyStore>();

        // Limite de requisições: público por IP, autenticado por usuário.
        var publicPerMinute = configuration.GetValue("RateLimit:PublicPerMinute", 120);
        var userPerMinute = configuration.GetValue("RateLimit:UserPerMinute", 1200);
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(PublicRateLimit, ctx => RateLimitPartition.GetFixedWindowLimiter(
                ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = publicPerMinute, Window = TimeSpan.FromMinutes(1) }));
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                RateLimitPartition.GetFixedWindowLimiter(
                    ctx.User.FindFirst(MawiClaims.UserId)?.Value ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = userPerMinute, Window = TimeSpan.FromMinutes(1) }));
        });

        services.AddOpenApi();
        var signalR = services.AddSignalR();
        var redisConnectionString = configuration["Realtime:RedisConnectionString"];
        if (!string.IsNullOrWhiteSpace(redisConnectionString))
        {
            signalR.AddStackExchangeRedis(redisConnectionString, o =>
            {
                o.Configuration.ChannelPrefix = RedisChannel.Literal("mawi-market");
                o.Configuration.AbortOnConnectFail = false;
            });
        }

        services.AddSingleton<IRealtimePublisher, SignalRRealtimePublisher>();
        services.AddHealthChecks()
            .AddNpgSql(sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString, name: "postgres", tags: ["ready"]);

        foreach (var module in modules)
        {
            module.Register(services, configuration);
        }

        return services;
    }

    public static WebApplication UseMarketWeb(this WebApplication app, IReadOnlyList<IModule> modules)
    {
        app.UseForwardedHeaders();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseAuthentication();
        app.UseMiddleware<AccessLogMiddleware>();
        app.UseRateLimiter();
        app.UseOutputCache();
        app.UseAuthorization();
        app.UseMiddleware<SellerScopeMiddleware>();
        app.UseMiddleware<IdempotencyMiddleware>();

        app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = _ => false });
        app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") });
        app.MapOpenApi();
        app.MapHub<MarketHub>(MarketHub.Path);

        var api = app.MapGroup(ApiPrefix);
        Files.MapPublicFiles(api);
        foreach (var module in modules)
        {
            module.MapEndpoints(api);
        }

        return app;
    }
}
