using System.Globalization;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Geo.Contracts;
using Mawi.Market.Modules.Geo.Domain;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Mawi.Market.SharedKernel.ValueObjects;
using NetTopologySuite.Geometries;

namespace Mawi.Market.Modules.Geo.Application;

// ---------- DTOs ----------

/// <summary>Ponto (graus decimais, WGS 84).</summary>
public sealed record LatLng(double Latitude, double Longitude);

/// <summary>Anel de um polígono (contorno), na ordem dos pontos.</summary>
public sealed record GeoRing(IReadOnlyList<LatLng> Points);

public sealed record CityDto(Guid Id, string Name, string State, string IbgeCode, string Status, IReadOnlyList<string> Verticals, double Latitude, double Longitude);

public sealed record AdminCityDto(Guid Id, string Name, string State, string IbgeCode, string Status, IReadOnlyList<string> Verticals, double Latitude, double Longitude, IReadOnlyList<GeoRing> Boundary, int Neighborhoods, DateTimeOffset? OpenedAt);

/// <summary>Cidade do ponto; <c>City</c> nulo = cidade não atendida (CA-GEO-03).</summary>
public sealed record ResolvedCityDto(CityDto? City, bool Served);

public sealed record NeighborhoodDto(Guid Id, string Name, IReadOnlyList<GeoRing> Area);

public sealed record SavedAddressDto(
    Guid Id,
    string? Label,
    string ZipCode,
    string Street,
    string Number,
    string? Complement,
    string? Reference,
    string District,
    string City,
    string State,
    double Latitude,
    double Longitude,
    Guid? CityId);

public sealed record DeliveryQuoteDto(bool Delivers, long? FeeCents, int? EtaMinutes, int DistanceMeters);

/// <summary>Faixa como a loja a edita; a geometria a tela desenha da origem, do polígono ou dos bairros.</summary>
public sealed record BandDto(string Kind, double? RadiusKm, LatLng[]? Polygon, IReadOnlyList<Guid>? NeighborhoodIds, long FeeCents, int EtaMinutes);

public sealed record DeliveryAreaDto(double? OriginLatitude, double? OriginLongitude, IReadOnlyList<BandDto> Bands, CityDto? City, IReadOnlyList<NeighborhoodDto> Neighborhoods);

public sealed record WaitlistJoinedDto(string OptOutToken);

internal static class GeoMap
{
    public static string Status(CityStatus status) => status switch
    {
        CityStatus.Open => CityStatuses.Open,
        CityStatus.Paused => CityStatuses.Paused,
        _ => CityStatuses.PreLaunch,
    };

    public static CityDto City(ServiceCity c) => new(c.Id, c.Name, c.State, c.IbgeCode, Status(c.Status), c.Verticals, c.Center.Y, c.Center.X);

    public static CityRef Ref(ServiceCity c) => new(c.Id, c.Name, c.State, Status(c.Status));

    public static SavedAddressDto Address(SavedAddress a) =>
        new(a.Id, a.Label, a.ZipCode, a.Street, a.Number, a.Complement, a.Reference, a.District, a.City, a.State, a.Location.Y, a.Location.X, a.CityId);

    public static string Kind(BandKind kind) => kind switch
    {
        BandKind.Radius => "radius",
        BandKind.Polygon => "polygon",
        _ => "neighborhoods",
    };

    public static BandKind? ParseKind(string? kind) => kind switch
    {
        "radius" => BandKind.Radius,
        "polygon" => BandKind.Polygon,
        "neighborhoods" => BandKind.Neighborhoods,
        _ => null,
    };

    public static BandDto Band(DeliveryBand b) => new(
        Kind(b.Kind),
        b.RadiusMeters / 1000.0,
        b.Kind == BandKind.Polygon ? [.. Points(Spatial.Ring(b.Area))] : null,
        b.Kind == BandKind.Neighborhoods ? b.NeighborhoodIds : null,
        b.FeeCents,
        b.EtaMinutes);

    public static IReadOnlyList<LatLng> Points(double[][] ring) => ring.Select(p => new LatLng(p[1], p[0])).ToList();

    public static IReadOnlyList<GeoRing> Rings(Geometry geometry) => Spatial.Rings(geometry).Select(r => new GeoRing(Points(r))).ToList();

    /// <summary>Pontos da tela → pares [lng, lat] do domínio.</summary>
    public static IReadOnlyList<double[]>? Coordinates(IReadOnlyList<LatLng>? points) => points?.Select(p => new[] { p.Longitude, p.Latitude }).ToList();

    public static string Money(long cents) => (cents / 100m).ToString("0.00", CultureInfo.InvariantCulture);
}

// ---------- Cidade do usuário e lista de espera ----------

/// <summary>Em que cidade o usuário está e se o MAWI já chegou (CA-GEO-03). Cidade em pré-lançamento ou pausada não atende.</summary>
public sealed record ResolveCityQuery(double Latitude, double Longitude) : IQuery<ResolvedCityDto>;

internal sealed class ResolveCityHandler(IGeoStore store) : IQueryHandler<ResolveCityQuery, ResolvedCityDto>
{
    public async Task<Result<ResolvedCityDto>> Handle(ResolveCityQuery request, CancellationToken cancellationToken)
    {
        if (!Spatial.IsValidCoordinate(request.Latitude, request.Longitude))
        {
            return GeoErrors.InvalidCoordinate;
        }

        var city = await store.ResolveCityAsync(Spatial.Point(request.Latitude, request.Longitude), cancellationToken);
        return new ResolvedCityDto(city is null ? null : GeoMap.City(city), city?.Status == CityStatus.Open);
    }
}

/// <summary>Cidades abertas, para quem escolhe a cidade sem dar a localização.</summary>
public sealed record ListOpenCitiesQuery : IQuery<IReadOnlyList<CityDto>>;

internal sealed class ListOpenCitiesHandler(IGeoStore store) : IQueryHandler<ListOpenCitiesQuery, IReadOnlyList<CityDto>>
{
    public async Task<Result<IReadOnlyList<CityDto>>> Handle(ListOpenCitiesQuery request, CancellationToken cancellationToken) =>
        (await store.ListCitiesAsync(cancellationToken)).Where(c => c.Status == CityStatus.Open).Select(GeoMap.City).ToList();
}

/// <summary>"Avise-me quando chegar" (RN-GEO-06). Repetir o mesmo contato e cidade não duplica.</summary>
public sealed record JoinWaitlistCommand(Guid? CityId, string? CityName, string? State, string? Contact, bool Consent) : ICommand<WaitlistJoinedDto>;

internal sealed class JoinWaitlistHandler(IGeoStore store, IClock clock) : ICommandHandler<JoinWaitlistCommand, WaitlistJoinedDto>
{
    public async Task<Result<WaitlistJoinedDto>> Handle(JoinWaitlistCommand request, CancellationToken cancellationToken)
    {
        if (request.CityId is { } cityId && await store.GetCityAsync(cityId, cancellationToken) is null)
        {
            return GeoErrors.CityNotFound;
        }

        var created = WaitlistEntry.Create(request.CityId, request.CityName, request.State, request.Contact, request.Consent, clock.UtcNow);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var existing = await store.FindWaitlistAsync(created.Value.Contact, request.CityId, created.Value.CityName, cancellationToken);
        if (existing is not null)
        {
            return new WaitlistJoinedDto(existing.OptOutToken);
        }

        store.Add(created.Value);
        await store.SaveChangesAsync(cancellationToken);
        return new WaitlistJoinedDto(created.Value.OptOutToken);
    }
}

public sealed record LeaveWaitlistCommand(string Token) : ICommand;

internal sealed class LeaveWaitlistHandler(IGeoStore store, IClock clock) : ICommandHandler<LeaveWaitlistCommand>
{
    public async Task<Result> Handle(LeaveWaitlistCommand request, CancellationToken cancellationToken)
    {
        var entry = await store.FindWaitlistByTokenAsync(request.Token, cancellationToken);
        if (entry is not null)
        {
            entry.OptOut(clock.UtcNow);
            await store.SaveChangesAsync(cancellationToken);
        }

        // Mesmo resultado com ou sem token válido: não revela quem está na lista.
        return Result.Success();
    }
}

// ---------- Endereços do consumidor ----------

public sealed record ListMyAddressesQuery : IQuery<IReadOnlyList<SavedAddressDto>>;

internal sealed class ListMyAddressesHandler(IGeoStore store, ICurrentUser user) : IQueryHandler<ListMyAddressesQuery, IReadOnlyList<SavedAddressDto>>
{
    public async Task<Result<IReadOnlyList<SavedAddressDto>>> Handle(ListMyAddressesQuery request, CancellationToken cancellationToken) =>
        user.UserId is { } id ? (await store.ListAddressesAsync(id, cancellationToken)).Select(GeoMap.Address).ToList() : Array.Empty<SavedAddressDto>();
}

/// <summary>
/// Salva o endereço com o ponto confirmado no mapa (RN-GEO-04). O servidor geocodifica o texto e, se o pino estiver a mais de
/// 300 m, pede <paramref name="ConfirmFarPin"/>.
/// </summary>
public sealed record SaveAddressCommand(
    string? Label,
    string ZipCode,
    string Street,
    string Number,
    string? Complement,
    string? Reference,
    string District,
    string City,
    string State,
    double? Latitude,
    double? Longitude,
    bool ConfirmFarPin = false) : ICommand<SavedAddressDto>;

internal sealed class SaveAddressHandler(IGeoStore store, IGeocoder geocoder, ICurrentUser user, IClock clock) : ICommandHandler<SaveAddressCommand, SavedAddressDto>
{
    public async Task<Result<SavedAddressDto>> Handle(SaveAddressCommand request, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } accountId)
        {
            return GeoErrors.AddressNotFound;
        }

        var address = Address.Create(request.ZipCode, request.Street, request.Number, request.District, request.City, request.State, request.Complement, request.Reference);
        if (address.IsFailure)
        {
            return address.Error;
        }

        if ((await store.ListAddressesAsync(accountId, cancellationToken)).Count >= SavedAddress.MaxPerAccount)
        {
            return GeoErrors.TooManyAddresses;
        }

        var a = address.Value;
        var geocoded = await geocoder.GeocodeAsync(new AddressQuery(a.Street, a.Number, a.District, a.City, a.State, a.ZipCode), cancellationToken);
        var city = request.Latitude is { } lat && request.Longitude is { } lng && Spatial.IsValidCoordinate(lat, lng)
            ? await store.ResolveCityAsync(Spatial.Point(lat, lng), cancellationToken)
            : null;

        var saved = SavedAddress.Create(
            accountId,
            request.Label,
            a,
            request.Latitude,
            request.Longitude,
            geocoded is null ? null : Spatial.Point(geocoded.Latitude, geocoded.Longitude),
            request.ConfirmFarPin,
            city?.Id,
            clock.UtcNow);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        store.Add(saved.Value);
        await store.SaveChangesAsync(cancellationToken);
        return GeoMap.Address(saved.Value);
    }
}

public sealed record DeleteAddressCommand(Guid AddressId) : ICommand;

internal sealed class DeleteAddressHandler(IGeoStore store, ICurrentUser user) : ICommandHandler<DeleteAddressCommand>
{
    public async Task<Result> Handle(DeleteAddressCommand request, CancellationToken cancellationToken)
    {
        var address = user.UserId is { } id ? await store.GetAddressAsync(request.AddressId, id, cancellationToken) : null;
        if (address is null)
        {
            return GeoErrors.AddressNotFound;
        }

        store.Remove(address);
        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>Frete da loja até um endereço salvo (CA-GEO-01, CA-GEO-02). Endereço de outra conta → 404 (CA-GEO-05).</summary>
public sealed record QuoteDeliveryQuery(Guid AddressId, Guid SellerId) : IQuery<DeliveryQuoteDto>;

internal sealed class QuoteDeliveryHandler(IGeoStore store, IDeliveryQuotes quotes, ICurrentUser user) : IQueryHandler<QuoteDeliveryQuery, DeliveryQuoteDto>
{
    public async Task<Result<DeliveryQuoteDto>> Handle(QuoteDeliveryQuery request, CancellationToken cancellationToken)
    {
        var address = user.UserId is { } id ? await store.GetAddressAsync(request.AddressId, id, cancellationToken) : null;
        if (address is null)
        {
            return GeoErrors.AddressNotFound;
        }

        var quote = await quotes.QuoteAsync(request.SellerId, address.Location.Y, address.Location.X, cancellationToken);
        return new DeliveryQuoteDto(quote.Delivers, quote.FeeCents, quote.EtaMinutes, quote.DistanceMeters);
    }
}

internal sealed class CustomerAddresses(IGeoStore store) : ICustomerAddresses
{
    public async Task<CustomerAddressRef?> GetAsync(Guid accountId, Guid addressId, CancellationToken cancellationToken)
    {
        var a = await store.GetAddressAsync(addressId, accountId, cancellationToken);
        if (a is null)
        {
            return null;
        }

        var text = $"{a.Street}, {a.Number}{(a.Complement is null ? string.Empty : $" - {a.Complement}")} - {a.District}, {a.City}/{a.State}";
        return new CustomerAddressRef(a.Id, text, a.Reference, a.City, a.State, a.Location.Y, a.Location.X);
    }
}

/// <summary>Cotação a partir do banco (implementação de <see cref="IDeliveryQuotes"/> para outros módulos).</summary>
internal sealed class DeliveryQuotes(IGeoStore store) : IDeliveryQuotes
{
    public async Task<DeliveryQuote> QuoteAsync(Guid sellerId, double latitude, double longitude, CancellationToken cancellationToken)
    {
        var point = Spatial.Point(latitude, longitude);
        var origin = await store.OriginOfAsync(sellerId, cancellationToken);
        var distance = origin is null ? 0 : (int)Math.Round(Spatial.DistanceMeters(origin, point));
        var band = await store.BestBandAsync(sellerId, point, cancellationToken);
        return band is null ? new DeliveryQuote(false, null, null, distance) : new DeliveryQuote(true, band.FeeCents, band.EtaMinutes, distance);
    }
}

// ---------- CEP e autocompletar ----------

public sealed record LookupCepQuery(string ZipCode) : IQuery<CepResult>;

internal sealed class LookupCepHandler(ICepLookup cep) : IQueryHandler<LookupCepQuery, CepResult>
{
    public async Task<Result<CepResult>> Handle(LookupCepQuery request, CancellationToken cancellationToken)
    {
        var parsed = Cep.Create(request.ZipCode);
        if (parsed.IsFailure)
        {
            return parsed.Error;
        }

        var found = await cep.LookupAsync(parsed.Value.Value, cancellationToken);
        return found is null ? Error.NotFound("geo.cep_not_found", "CEP não encontrado.") : found;
    }
}

public sealed record AutocompleteAddressQuery(string Query) : IQuery<IReadOnlyList<AddressSuggestion>>;

internal sealed class AutocompleteAddressHandler(IAddressAutocomplete autocomplete) : IQueryHandler<AutocompleteAddressQuery, IReadOnlyList<AddressSuggestion>>
{
    public async Task<Result<IReadOnlyList<AddressSuggestion>>> Handle(AutocompleteAddressQuery request, CancellationToken cancellationToken)
    {
        var q = request.Query?.Trim() ?? string.Empty;
        return q.Length < 3 ? Array.Empty<AddressSuggestion>() : Result.Success(await autocomplete.SuggestAsync(q[..Math.Min(q.Length, 120)], cancellationToken));
    }
}

// ---------- Área de entrega da loja ----------

internal static class StoreCity
{
    public static async Task<ServiceCity?> OfAsync(Guid sellerId, ISellerDirectory sellers, IGeoStore store, CancellationToken cancellationToken) =>
        await sellers.GetCityAsync(sellerId, cancellationToken) is { } c ? await store.FindCityByKeyAsync(ServiceCity.KeyOf(c.City, c.State), cancellationToken) : null;
}

public sealed record GetMyDeliveryAreaQuery : IQuery<DeliveryAreaDto>;

internal sealed class GetMyDeliveryAreaHandler(IGeoStore store, ISellerDirectory sellers, ISellerContext context) : IQueryHandler<GetMyDeliveryAreaQuery, DeliveryAreaDto>
{
    public async Task<Result<DeliveryAreaDto>> Handle(GetMyDeliveryAreaQuery request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        var area = await store.GetMyAreaAsync(cancellationToken);
        var city = await StoreCity.OfAsync(sellerId, sellers, store, cancellationToken);
        var neighborhoods = city is null ? [] : await store.ListNeighborhoodsAsync(city.Id, cancellationToken);
        return new DeliveryAreaDto(
            area?.Origin?.Y,
            area?.Origin?.X,
            area?.Bands.OrderBy(b => b.Position).Select(GeoMap.Band).ToList() ?? [],
            city is null ? null : GeoMap.City(city),
            neighborhoods.Select(n => new NeighborhoodDto(n.Id, n.Name, GeoMap.Rings(n.Area))).ToList());
    }
}

/// <summary>Troca as faixas de entrega da loja (RN-GEO-05). Só dono e gerente.</summary>
public sealed record SetDeliveryAreaCommand(double? OriginLatitude, double? OriginLongitude, IReadOnlyList<BandDto> Bands) : ICommand;

internal sealed class SetDeliveryAreaHandler(IGeoStore store, ISellerDirectory sellers, ISellerContext context, ICurrentUser user, IAuditTrail audit)
    : ICommandHandler<SetDeliveryAreaCommand>
{
    public async Task<Result> Handle(SetDeliveryAreaCommand request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        if (user.UserId is not { } accountId || !await sellers.CanEditStoreAsync(sellerId, accountId, cancellationToken))
        {
            return Error.Forbidden("sellers.role_forbidden", "Seu papel na loja não permite essa ação.");
        }

        var specs = new List<BandSpec>();
        foreach (var band in request.Bands ?? [])
        {
            if (GeoMap.ParseKind(band.Kind) is not { } kind)
            {
                return Error.Validation("geo.band_kind_invalid", "Tipo de faixa desconhecido.");
            }

            specs.Add(new BandSpec(kind, band.RadiusKm, GeoMap.Coordinates(band.Polygon), band.NeighborhoodIds, band.FeeCents, band.EtaMinutes));
        }

        var city = await StoreCity.OfAsync(sellerId, sellers, store, cancellationToken);
        var neighborhoods = city is null ? [] : await store.ListNeighborhoodsAsync(city.Id, cancellationToken);

        var area = await store.GetMyAreaAsync(cancellationToken);
        var before = area is null ? null : Summary(area);
        if (area is null)
        {
            area = DeliveryArea.Create(sellerId);
            store.Add(area);
        }

        var replaced = area.Replace(request.OriginLatitude, request.OriginLongitude, specs, neighborhoods.ToDictionary(n => n.Id, n => (Geometry)n.Area));
        if (replaced.IsFailure)
        {
            return replaced;
        }

        audit.Record(new AuditChange(sellerId, "delivery_area", area.Id, "delivery_area.changed", before, Summary(area)));
        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private static Dictionary<string, string?> Summary(DeliveryArea area) => new()
    {
        ["bands"] = string.Join("; ", area.Bands.OrderBy(b => b.Position).Select(b =>
            $"{GeoMap.Kind(b.Kind)}{(b.RadiusMeters is { } r ? $" {r / 1000.0:0.#} km" : string.Empty)}: R$ {GeoMap.Money(b.FeeCents)}, {b.EtaMinutes} min")),
    };
}

// ---------- Cidades e bairros (backoffice) ----------

public sealed record ListCitiesQuery : IQuery<IReadOnlyList<AdminCityDto>>;

internal sealed class ListCitiesHandler(IGeoStore store) : IQueryHandler<ListCitiesQuery, IReadOnlyList<AdminCityDto>>
{
    public async Task<Result<IReadOnlyList<AdminCityDto>>> Handle(ListCitiesQuery request, CancellationToken cancellationToken)
    {
        var list = new List<AdminCityDto>();
        foreach (var c in (await store.ListCitiesAsync(cancellationToken)).OrderBy(c => c.State).ThenBy(c => c.Name))
        {
            var count = (await store.ListNeighborhoodsAsync(c.Id, cancellationToken)).Count;
            list.Add(new AdminCityDto(c.Id, c.Name, c.State, c.IbgeCode, GeoMap.Status(c.Status), c.Verticals, c.Center.Y, c.Center.X, GeoMap.Rings(c.Boundary), count, c.OpenedAt));
        }

        return list;
    }
}

public sealed record CreateCityCommand(string Name, string State, string IbgeCode, double Latitude, double Longitude, double? RadiusKm, IReadOnlyList<LatLng>? Boundary) : ICommand<CityDto>;

internal sealed class CreateCityHandler(IGeoStore store, IAuditTrail audit, IClock clock) : ICommandHandler<CreateCityCommand, CityDto>
{
    public async Task<Result<CityDto>> Handle(CreateCityCommand request, CancellationToken cancellationToken)
    {
        var created = ServiceCity.Create(request.Name, request.State, request.IbgeCode, request.Latitude, request.Longitude, request.RadiusKm, GeoMap.Coordinates(request.Boundary), clock.UtcNow);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var city = created.Value;
        if (await store.CityExistsAsync(city.Key, city.IbgeCode, cancellationToken))
        {
            return GeoErrors.CityExists;
        }

        store.Add(city);
        audit.Record(new AuditChange(null, "city", city.Id, "city.created", After: new Dictionary<string, string?> { ["name"] = $"{city.Name}/{city.State}", ["ibgeCode"] = city.IbgeCode }));
        await store.SaveChangesAsync(cancellationToken);
        return GeoMap.City(city);
    }
}

public sealed record ChangeCityStatusCommand(Guid CityId, bool Open) : ICommand;

internal sealed class ChangeCityStatusHandler(IGeoStore store, IAuditTrail audit, IClock clock) : ICommandHandler<ChangeCityStatusCommand>
{
    public async Task<Result> Handle(ChangeCityStatusCommand request, CancellationToken cancellationToken)
    {
        var city = await store.GetCityAsync(request.CityId, cancellationToken);
        if (city is null)
        {
            return GeoErrors.CityNotFound;
        }

        var before = GeoMap.Status(city.Status);
        var changed = request.Open ? city.Open(clock.UtcNow) : city.Pause();
        if (changed.IsFailure)
        {
            return changed;
        }

        audit.Record(new AuditChange(null, "city", city.Id, request.Open ? "city.opened" : "city.paused",
            new Dictionary<string, string?> { ["status"] = before }, new Dictionary<string, string?> { ["status"] = GeoMap.Status(city.Status) }));
        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>Importa (ou atualiza pelo nome) os bairros de uma cidade a partir de GeoJSON. Bairro fora do arquivo é removido.</summary>
public sealed record ImportNeighborhoodsCommand(Guid CityId, string GeoJson) : ICommand<int>;

internal sealed class ImportNeighborhoodsHandler(IGeoStore store, IAuditTrail audit) : ICommandHandler<ImportNeighborhoodsCommand, int>
{
    public async Task<Result<int>> Handle(ImportNeighborhoodsCommand request, CancellationToken cancellationToken)
    {
        var city = await store.GetCityAsync(request.CityId, cancellationToken);
        if (city is null)
        {
            return GeoErrors.CityNotFound;
        }

        var parsed = NeighborhoodGeoJson.Parse(request.GeoJson ?? string.Empty);
        if (parsed is null)
        {
            return GeoErrors.InvalidNeighborhoods;
        }

        var existing = (await store.ListNeighborhoodsAsync(city.Id, cancellationToken)).ToDictionary(n => n.Name.ToUpperInvariant());
        foreach (var (name, area) in parsed)
        {
            if (existing.Remove(name.ToUpperInvariant(), out var current))
            {
                current.Reshape(area);
            }
            else
            {
                store.Add(Neighborhood.Create(city.Id, name, area));
            }
        }

        foreach (var gone in existing.Values)
        {
            store.Remove(gone);
        }

        audit.Record(new AuditChange(null, "city", city.Id, "city.neighborhoods_imported", After: new Dictionary<string, string?> { ["count"] = parsed.Count.ToString(CultureInfo.InvariantCulture) }));
        await store.SaveChangesAsync(cancellationToken);
        return parsed.Count;
    }
}

public sealed record ListNeighborhoodsQuery(Guid CityId) : IQuery<IReadOnlyList<NeighborhoodDto>>;

internal sealed class ListNeighborhoodsHandler(IGeoStore store) : IQueryHandler<ListNeighborhoodsQuery, IReadOnlyList<NeighborhoodDto>>
{
    public async Task<Result<IReadOnlyList<NeighborhoodDto>>> Handle(ListNeighborhoodsQuery request, CancellationToken cancellationToken) =>
        (await store.ListNeighborhoodsAsync(request.CityId, cancellationToken)).OrderBy(n => n.Name).Select(n => new NeighborhoodDto(n.Id, n.Name, GeoMap.Rings(n.Area))).ToList();
}

/// <summary>Consulta de cidade para outros módulos.</summary>
internal sealed class CityDirectory(IGeoStore store) : ICityDirectory
{
    public async Task<CityRef?> FindByNameAsync(string name, string state, CancellationToken cancellationToken) =>
        await store.FindCityByKeyAsync(ServiceCity.KeyOf(name, state), cancellationToken) is { } city ? GeoMap.Ref(city) : null;

    public async Task<CityRef?> ResolveAsync(double latitude, double longitude, CancellationToken cancellationToken) =>
        Spatial.IsValidCoordinate(latitude, longitude) && await store.ResolveCityAsync(Spatial.Point(latitude, longitude), cancellationToken) is { } city ? GeoMap.Ref(city) : null;
}

/// <summary>Eventos de domínio → eventos de integração (Outbox, mesma transação).</summary>
internal sealed class PublishGeoEvents(IEventBus bus) : IDomainEventHandler<CityOpened>, IDomainEventHandler<CityPaused>
{
    public Task Handle(CityOpened domainEvent, CancellationToken cancellationToken)
    {
        bus.Publish(new CityOpenedIntegrationEvent(domainEvent.CityId, domainEvent.Name, domainEvent.State));
        return Task.CompletedTask;
    }

    public Task Handle(CityPaused domainEvent, CancellationToken cancellationToken)
    {
        bus.Publish(new CityPausedIntegrationEvent(domainEvent.CityId));
        return Task.CompletedTask;
    }
}
