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
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Listings.Contracts;
using Mawi.Market.Modules.Trust.Application;
using Mawi.Market.Modules.Trust.Contracts;
using Mawi.Market.Modules.Trust.Infrastructure.Persistence;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Modules;

namespace Mawi.Market.Modules.Trust.Infrastructure;

/// <summary>Módulo Confiança e Segurança: moderação automática, fila humana, denúncias, proibidos e bloqueios (SPEC-TNS-001).</summary>
public sealed class TrustModule : IModule, IModuleMigrator
{
    public string Code => TrustModuleInfo.Code;

    public bool IsCore => false;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<TrustDbContext>(
            TrustModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);

        var options = configuration.GetSection(TrustOptions.Section).Get<TrustOptions>() ?? new TrustOptions();
        services.AddSingleton(options);
        services.AddScoped<ITrustStore, TrustStore>();
        services.AddScoped<TrustModerationEngine>();
        // Substitui as portas padrão de Listings e Identity pelas implementações reais do módulo Trust.
        services.AddScoped<IListingModerationGate, TrustListingModerationGate>();
        services.AddScoped<ITextSafetyAnalyzer, TrustTextSafetyAnalyzer>();
        services.AddScoped<IBanRegistry, TrustBanRegistry>();
        services.AddHandlersFromAssembly(typeof(TrustOptions).Assembly);

        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<TrustDbContext>>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        var userTrust = api.MapGroup("/trust").WithTags("Trust").RequireAuthorization();

        userTrust.MapPost("/reports", async (CreateReportBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new CreateReportCommand(body.TargetType, body.TargetId, body.Reason, body.Details), ct)).ToCreated(r => $"/api/v1/trust/reports/{r.ReportId}"))
            .Produces<TrustReportResultDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("CreateTrustReport");

        userTrust.MapPost("/analyze-text", async (AnalyzeTextBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new AnalyzeTextCommand(body.Text, body.Context, body.ReferenceId), ct)).ToHttp())
            .Produces<TextSafetyResult>()
            .ProducesValidationProblem()
            .WithName("AnalyzeTrustText");

        var myTrust = api.MapGroup("/me/trust").WithTags("MyTrust").RequireAuthorization();

        myTrust.MapGet("/status", async (string? city, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new GetMyTrustStatusQuery(city), ct)).ToHttp())
            .Produces<MyTrustStatusDto>()
            .WithName("GetMyTrustStatus");

        myTrust.MapGet("/appeals", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListMyAppealsQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<AppealDto>>()
            .WithName("ListMyAppeals");

        myTrust.MapPost("/appeals", async (CreateAppealBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new CreateAppealCommand(body.ListingId, body.Justification), ct)).ToCreated(a => $"/api/v1/me/trust/appeals/{a.Id}"))
            .Produces<AppealDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("CreateModerationAppeal");

        var mod = api.MapGroup("/admin/trust").WithTags("BackofficeTrust").RequirePermission(TrustPermissions.Moderate);

        mod.MapGet("/cases", async (string? status, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListModerationCasesQuery(status), ct)).ToHttp())
            .Produces<IReadOnlyList<ModerationCaseDto>>()
            .WithName("ListModerationCases");

        mod.MapPost("/cases/{id:guid}/decide", async (Guid id, DecideCaseBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new DecideModerationCaseCommand(id, body.Action, body.Reason), ct)).ToHttp())
            .Produces<ModerationCaseDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("DecideModerationCase");

        mod.MapGet("/decisions", async (string targetType, Guid targetId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListTargetDecisionsQuery(targetType, targetId), ct)).ToHttp())
            .Produces<IReadOnlyList<ModerationDecisionDto>>()
            .WithName("ListTargetModerationDecisions");

        mod.MapGet("/appeals", async (string? status, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListAppealsQuery(status), ct)).ToHttp())
            .Produces<IReadOnlyList<AppealDto>>()
            .WithName("ListModerationAppeals");

        mod.MapPost("/appeals/{id:guid}/decide", async (Guid id, DecideAppealBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new DecideAppealCommand(id, body.Approve, body.Note), ct)).ToHttp())
            .Produces<AppealDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("DecideModerationAppeal");

        mod.MapGet("/risk-signals", async (Guid? accountId, int? limit, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListRiskSignalsQuery(accountId, limit ?? 50), ct)).ToHttp())
            .Produces<IReadOnlyList<RiskSignalDto>>()
            .WithName("ListRiskSignals");

        var manage = api.MapGroup("/admin/trust").WithTags("BackofficeTrust").RequirePermission(TrustPermissions.Manage);

        manage.MapGet("/prohibited-terms", async (bool? activeOnly, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListProhibitedTermsQuery(activeOnly ?? false), ct)).ToHttp())
            .Produces<IReadOnlyList<ProhibitedTermDto>>()
            .WithName("ListProhibitedTerms");

        manage.MapPost("/prohibited-terms", async (ProhibitedTermBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new CreateProhibitedTermCommand(body.Term, body.CategoryGroup, body.Severity, body.ReasonMessage), ct)).ToCreated(t => $"/api/v1/admin/trust/prohibited-terms/{t.Id}"))
            .Produces<ProhibitedTermDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("CreateProhibitedTerm");

        manage.MapPut("/prohibited-terms/{id:guid}", async (Guid id, UpdateProhibitedTermBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new UpdateProhibitedTermCommand(id, body.Term, body.CategoryGroup, body.Severity, body.ReasonMessage, body.Active), ct)).ToHttp())
            .Produces<ProhibitedTermDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("UpdateProhibitedTerm");

        manage.MapDelete("/prohibited-terms/{id:guid}", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new DeactivateProhibitedTermCommand(id), ct)).ToHttp())
            .Produces<ProhibitedTermDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("DeactivateProhibitedTerm");

        manage.MapGet("/prohibited-terms/{id:guid}/history", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListProhibitedTermHistoryQuery(id), ct)).ToHttp())
            .Produces<IReadOnlyList<ProhibitedTermHistoryDto>>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("ListProhibitedTermHistory");

        manage.MapGet("/sanctions", async (Guid? accountId, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListSanctionsQuery(accountId), ct)).ToHttp())
            .Produces<IReadOnlyList<SanctionDto>>()
            .WithName("ListAccountSanctions");

        manage.MapPost("/sanctions", async (ApplySanctionBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ApplySanctionCommand(body.AccountId, body.Kind, body.Reason, body.DurationDays), ct)).ToCreated(s => $"/api/v1/admin/trust/sanctions/{s.Id}"))
            .Produces<SanctionDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("ApplyAccountSanction");
    }

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<TrustDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
        await ProhibitedTermsSeed.EnsureAsync(db, cancellationToken);
    }
}

public sealed record CreateReportBody(string TargetType, Guid TargetId, string Reason, string? Details);

public sealed record AnalyzeTextBody(string Text, string? Context, Guid? ReferenceId);

public sealed record CreateAppealBody(Guid ListingId, string Justification);

public sealed record DecideCaseBody(string Action, string Reason);

public sealed record DecideAppealBody(bool Approve, string Note);

public sealed record ProhibitedTermBody(string Term, string CategoryGroup, string Severity, string ReasonMessage);

public sealed record UpdateProhibitedTermBody(string Term, string CategoryGroup, string Severity, string ReasonMessage, bool Active);

public sealed record ApplySanctionBody(Guid AccountId, string Kind, string Reason, int? DurationDays);
