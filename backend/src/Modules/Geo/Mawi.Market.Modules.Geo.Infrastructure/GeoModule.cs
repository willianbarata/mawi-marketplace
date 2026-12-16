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
using Mawi.Market.Modules.Geo.Application;
using Mawi.Market.Modules.Geo.Contracts;
using Mawi.Market.Modules.Geo.Infrastructure.Persistence;
using Mawi.Market.Web;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Modules;
using Mawi.Market.Web.Sellers;

namespace Mawi.Market.Modules.Geo.Infrastructure;

/// <summary>Cidades atendidas, endereços e áreas de entrega (SPEC-GEO-001).</summary>
public sealed class GeoModule : IModule, IModuleMigrator
{
    public string Code => GeoModuleInfo.Code;

    public bool IsCore => true;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<GeoDbContext>(
            GeoModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);
        services.AddScoped<IGeoStore, GeoStore>();
        services.AddScoped<ICityDirectory, CityDirectory>();
        services.AddScoped<IDeliveryQuotes, DeliveryQuotes>();
        services.AddScoped<IGeoSearchSource, GeoSearchSource>();
        services.AddScoped<ICustomerAddresses, CustomerAddresses>();

        var provider = configuration.GetValue("Geo:Provider", "simulated");
        if (!string.Equals(provider, "simulated", StringComparison.OrdinalIgnoreCase))
        {
            // Provedor real (Google, ADR-004) ainda não aprovado nem contratado.
            throw new NotSupportedException($"Provedor de mapas '{provider}' ainda não implementado.");
        }

        services.AddSingleton<SimulatedMaps>();
        services.AddSingleton<IAddressAutocomplete>(sp => sp.GetRequiredService<SimulatedMaps>());
        services.AddSingleton<ICepLookup>(sp => sp.GetRequiredService<SimulatedMaps>());
        services.AddScoped<IGeocoder>(sp => new CachedGeocoder(
            sp.GetRequiredService<GeoDbContext>(),
            sp.GetRequiredService<SimulatedMaps>(),
            sp.GetRequiredService<Mawi.Market.SharedKernel.Time.IClock>()));

        services.AddHandlersFromAssembly(typeof(IGeoStore).Assembly);
        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<GeoDbContext>>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        var pub = api.MapGroup("/public").WithTags("Public").AllowAnonymous().RequireRateLimiting(WebComposition.PublicRateLimit);

        pub.MapGet("/cities/resolve", async (double lat, double lng, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ResolveCityQuery(lat, lng), ct)).ToHttp())
            .Produces<ResolvedCityDto>()
            .ProducesValidationProblem()
            .CacheOutput(PublicCache.Long)
            .WithName("ResolveCity");

        pub.MapGet("/cities", async (IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new ListOpenCitiesQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<CityDto>>()
            .CacheOutput(PublicCache.Long)
            .WithName("ListOpenCities");

        pub.MapPost("/waitlist", async (JoinWaitlistCommand body, IDispatcher dispatcher, CancellationToken ct) =>
            {
                var result = await dispatcher.Send(body, ct);
                return result.IsSuccess ? Results.Accepted(value: result.Value) : ResultExtensions.Problem(result.Error);
            })
            .Produces<WaitlistJoinedDto>(StatusCodes.Status202Accepted)
            .ProducesValidationProblem()
            .WithName("JoinWaitlist");

        pub.MapDelete("/waitlist/{token}", async (string token, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new LeaveWaitlistCommand(token), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("LeaveWaitlist");

        var me = api.MapGroup("/me/addresses").WithTags("Me").RequireAuthorization();

        me.MapGet("/", async (IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new ListMyAddressesQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<SavedAddressDto>>()
            .WithName("ListMyAddresses");

        me.MapPost("/", async (SaveAddressCommand body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(body, ct)).ToCreated(a => $"/api/v1/me/addresses/{a.Id}"))
            .Produces<SavedAddressDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .WithName("SaveMyAddress");

        me.MapDelete("/{id:guid}", async (Guid id, IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new DeleteAddressCommand(id), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("DeleteMyAddress");

        me.MapGet("/{id:guid}/quote", async (Guid id, Guid sellerId, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new QuoteDeliveryQuery(id, sellerId), ct)).ToHttp())
            .Produces<DeliveryQuoteDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("QuoteDelivery");

        var geo = api.MapGroup("/geo").WithTags("Geo").RequireAuthorization();

        geo.MapGet("/autocomplete", async (string q, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new AutocompleteAddressQuery(q), ct)).ToHttp())
            .Produces<IReadOnlyList<AddressSuggestion>>()
            .WithName("AutocompleteAddress");

        geo.MapGet("/cep/{cep}", async (string cep, IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new LookupCepQuery(cep), ct)).ToHttp())
            .Produces<CepResult>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("LookupCep");

        geo.MapGet("/cities/{id:guid}/neighborhoods", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ListNeighborhoodsQuery(id), ct)).ToHttp())
            .Produces<IReadOnlyList<NeighborhoodDto>>()
            .WithName("ListNeighborhoods");

        var store = api.MapGroup("/seller/delivery-zones").WithTags("Store").RequireSeller();

        store.MapGet("/", async (IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new GetMyDeliveryAreaQuery(), ct)).ToHttp())
            .Produces<DeliveryAreaDto>()
            .WithName("GetDeliveryZones");

        store.MapPut("/", async (SetDeliveryAreaCommand body, IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(body, ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("SetDeliveryZones");

        var admin = api.MapGroup("/admin/cities").WithTags("Backoffice").RequirePermission(GeoPermissions.Manage);

        admin.MapGet("/", async (IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new ListCitiesQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<AdminCityDto>>()
            .WithName("ListCities");

        admin.MapPost("/", async (CreateCityCommand body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(body, ct)).ToCreated(c => $"/api/v1/admin/cities/{c.Id}"))
            .Produces<CityDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("CreateCity");

        admin.MapPost("/{id:guid}/open", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ChangeCityStatusCommand(id, true), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("OpenCity");

        admin.MapPost("/{id:guid}/pause", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ChangeCityStatusCommand(id, false), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("PauseCity");

        admin.MapPut("/{id:guid}/neighborhoods", async (Guid id, NeighborhoodsImportRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ImportNeighborhoodsCommand(id, body.GeoJson), ct)).ToHttp())
            .Produces<int>()
            .ProducesValidationProblem()
            .WithName("ImportNeighborhoods");
    }

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<GeoDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}

public sealed record NeighborhoodsImportRequest(string GeoJson);
