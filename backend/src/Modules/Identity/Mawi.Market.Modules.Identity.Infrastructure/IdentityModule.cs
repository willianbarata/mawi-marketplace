using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mawi.Market.Application;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Identity.Application;
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Identity.Domain;
using Mawi.Market.Modules.Identity.Infrastructure.Persistence;
using Mawi.Market.SharedKernel.Time;
using Mawi.Market.Web;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Modules;

namespace Mawi.Market.Modules.Identity.Infrastructure;

/// <summary>Login por telefone, conta única e sessões por aparelho (SPEC-IDN-001).</summary>
public sealed class IdentityModule : IModule, IModuleMigrator
{
    public string Code => IdentityModuleInfo.Code;

    public bool IsCore => true;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<IdentityDbContext>(
            IdentityModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);
        services.AddScoped<IIdentityUnitOfWork>(sp => sp.GetRequiredService<IdentityDbContext>());
        services.AddScoped<IAccountRepository, AccountRepository>();
        services.AddScoped<IOtpChallengeRepository, OtpChallengeRepository>();
        services.AddScoped<ISessionRepository, SessionRepository>();
        services.AddScoped<IAccountDirectory, AccountDirectory>();
        services.AddScoped<IBanRegistry, DefaultBanRegistry>();
        services.AddScoped<IAccountEnforcement, AccountEnforcementService>();

        var options = configuration.GetSection(IdentityOptions.Section).Get<IdentityOptions>() ?? new IdentityOptions();
        services.AddSingleton(options);
        services.AddSingleton<IAuthSecrets, AuthSecrets>();
        services.AddSingleton<IAccessTokenIssuer, JwtAccessTokenIssuer>();
        if (!string.Equals(options.OtpProvider, "simulated", StringComparison.OrdinalIgnoreCase))
        {
            // Provedor real de WhatsApp/SMS ainda não escolhido (SPEC-IDN-001 §9).
            throw new NotSupportedException($"Provedor de OTP '{options.OtpProvider}' ainda não implementado.");
        }

        services.AddSingleton<SimulatedOtpOutbox>();
        services.AddSingleton<IOtpSender, SimulatedOtpSender>();

        services.AddHandlersFromAssembly(typeof(IdentityOptions).Assembly);
        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<IdentityDbContext>>();
            services.AddSingleton<IHostedService, OtpChallengeCleanup>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        if (api.ServiceProvider.GetRequiredService<IHostEnvironment>().IsProduction())
        {
            throw new InvalidOperationException("O envio simulado de códigos não pode rodar em produção.");
        }

        var auth = api.MapGroup("/auth").WithTags("Auth").AllowAnonymous().RequireRateLimiting(WebComposition.PublicRateLimit);

        auth.MapPost("/otp", async (OtpRequest body, HttpContext http, IDispatcher dispatcher, CancellationToken ct) =>
            {
                var result = await dispatcher.Send(new RequestOtpCommand(body.Phone, Ip(http)), ct);
                return result.IsSuccess ? Results.Accepted(value: result.Value) : ResultExtensions.Problem(result.Error);
            })
            .Produces<OtpRequested>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("RequestOtp");

        auth.MapPost("/otp/verify", async (VerifyOtpRequest body, HttpContext http, IDispatcher dispatcher, CancellationToken ct) =>
            {
                var result = await dispatcher.Send(new VerifyOtpCommand(body.Phone, body.Code, body.App, body.DeviceId, body.DeviceName, body.Platform, Ip(http)), ct);
                if (result.IsSuccess)
                {
                    // CA-AUD-01: o login fica registrado com IP, porta e data/hora.
                    http.RequestServices.GetService<IAccessLog>()?.Record(result.Value.AccountId, $"login {body.App}", body.DeviceId);
                }

                return result.ToHttp();
            })
            .Produces<AuthTokens>()
            .ProducesValidationProblem()
            .WithName("VerifyOtp");

        auth.MapPost("/refresh", async (RefreshRequest body, HttpContext http, IDispatcher dispatcher, CancellationToken ct) =>
            {
                var result = await dispatcher.Send(new RefreshSessionCommand(body.RefreshToken, body.App, Ip(http)), ct);
                if (result.IsSuccess)
                {
                    http.RequestServices.GetService<IAccessLog>()?.Record(result.Value.AccountId, $"session.refresh {body.App}");
                }

                return result.ToHttp();
            })
            .Produces<AuthTokens>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("RefreshSession");

        var me = api.MapGroup("/me").WithTags("Me").RequireAuthorization();

        me.MapGet("/", async (IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new GetMeQuery(), ct)).ToHttp())
            .Produces<MeDto>()
            .WithName("GetMe");

        me.MapPatch("/", async (UpdateMeRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new UpdateMeCommand(body.Name, body.Email, body.BirthDate), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .WithName("UpdateMe");

        me.MapPut("/cpf", async (CpfRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new SetCpfCommand(body.Cpf), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("SetMyCpf");

        me.MapGet("/sessions", async (ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ListMySessionsQuery(CurrentSession(user)), ct)).ToHttp())
            .Produces<IReadOnlyList<SessionDto>>()
            .WithName("ListMySessions");

        me.MapDelete("/sessions/{id:guid}", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new RevokeMySessionCommand(id), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("RevokeMySession");

        me.MapPost("/logout", async (ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken ct) =>
                CurrentSession(user) is { } sid ? (await dispatcher.Send(new RevokeMySessionCommand(sid), ct)).ToHttp() : Results.NoContent())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("Logout");

        me.MapPost("/deletion", async (IDispatcher dispatcher, CancellationToken ct) =>
            {
                var result = await dispatcher.Send(new DeleteMyAccountCommand(), ct);
                return result.IsSuccess ? Results.Accepted() : ResultExtensions.Problem(result.Error);
            })
            .Produces(StatusCodes.Status202Accepted)
            .WithName("DeleteMyAccount");

        var admin = api.MapGroup("/admin/accounts").WithTags("Backoffice").RequirePermission(IdentityPermissions.Block);

        admin.MapPost("/{id:guid}/block", async (Guid id, BlockRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new BlockAccountCommand(id, body.Reason), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("BlockAccount");

        admin.MapPost("/{id:guid}/unblock", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new UnblockAccountCommand(id), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("UnblockAccount");
    }

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<IdentityDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }

    private static string? Ip(HttpContext http) => http.Connection.RemoteIpAddress?.ToString();

    private static Guid? CurrentSession(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(JwtAccessTokenIssuer.SessionClaim), out var id) ? id : null;
}

public sealed record OtpRequest(string Phone);

public sealed record VerifyOtpRequest(string Phone, string Code, string App, string DeviceId, string? DeviceName, string? Platform);

public sealed record RefreshRequest(string RefreshToken, string App);

public sealed record UpdateMeRequest(string? Name, string? Email, DateOnly? BirthDate);

public sealed record CpfRequest(string Cpf);

public sealed record BlockRequest(string Reason);

/// <summary>Apaga desafios de código com mais de 1 dia (dado sem uso depois do login).</summary>
internal sealed class OtpChallengeCleanup(IServiceScopeFactory scopes, IClock clock, ILogger<OtpChallengeCleanup> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
                var cutoff = clock.UtcNow.AddDays(-1);
                var removed = await db.OtpChallenges.Where(x => x.IssuedAt < cutoff).ExecuteDeleteAsync(stoppingToken);
                if (removed > 0)
                {
                    logger.LogInformation("Códigos antigos removidos: {Count}", removed);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Falha ao limpar códigos antigos");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
