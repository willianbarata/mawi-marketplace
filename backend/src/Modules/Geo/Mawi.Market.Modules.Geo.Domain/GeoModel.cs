using System.Security.Cryptography;
using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.ValueObjects;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Union;

namespace Mawi.Market.Modules.Geo.Domain;

public static class GeoErrors
{
    public static readonly Error CityNotFound = Error.NotFound("geo.city_not_found", "Cidade não encontrada.");
    public static readonly Error CityExists = Error.Conflict("geo.city_exists", "Essa cidade já está cadastrada.");
    public static readonly Error InvalidCity = Error.Validation("geo.city_invalid", "Informe nome, UF e código IBGE (7 dígitos) da cidade.");
    public static readonly Error InvalidCoordinate = Error.Validation("geo.coordinate_invalid", "Ponto no mapa inválido.");
    public static readonly Error InvalidBoundary = Error.Validation("geo.boundary_invalid", "Limite da cidade inválido: informe um raio entre 1 e 60 km ou um polígono.");
    public static readonly Error InvalidTransition = Error.Conflict("geo.city_transition_invalid", "A cidade não pode mudar para essa situação agora.");
    public static readonly Error InvalidNeighborhoods = Error.Validation("geo.neighborhoods_invalid", "Arquivo de bairros inválido: use GeoJSON com polígonos e a propriedade \"name\".");
    public static readonly Error AddressNotFound = Error.NotFound("geo.address_not_found", "Endereço não encontrado.");
    public static readonly Error TooManyAddresses = Error.Validation("geo.addresses_limit", "Limite de 20 endereços salvos.");
    public static readonly Error PinRequired = Error.Validation("geo.pin_required", "Confirme o ponto no mapa.");
    public static readonly Error InvalidLabel = Error.Validation("geo.label_invalid", "Apelido do endereço com até 40 caracteres.");
    public static readonly Error TooManyBands = Error.Validation("geo.bands_limit", "No máximo 5 faixas de entrega.");
    public static readonly Error OriginRequired = Error.Validation("geo.origin_required", "Marque a loja no mapa para usar faixas por raio.");
    public static readonly Error InvalidRadius = Error.Validation("geo.radius_invalid", "Raio entre 0,1 e 50 km.");
    public static readonly Error InvalidPolygon = Error.Validation("geo.polygon_invalid", "Desenhe a área com pelo menos 3 pontos, sem cruzar as linhas.");
    public static readonly Error InvalidBandNeighborhoods = Error.Validation("geo.band_neighborhoods_invalid", "Escolha bairros da cidade da loja.");
    public static readonly Error InvalidFee = Error.Validation("geo.fee_invalid", "Taxa entre R$ 0,00 e R$ 100,00.");
    public static readonly Error InvalidEta = Error.Validation("geo.eta_invalid", "Tempo estimado entre 5 e 240 minutos.");
    public static readonly Error InvalidContact = Error.Validation("geo.contact_invalid", "Informe um celular com DDD ou um e-mail.");
    public static readonly Error ConsentRequired = Error.Validation("geo.consent_required", "Para avisar você, precisamos do seu consentimento.");

    /// <summary>RN-GEO-04: pino a mais de 300 m do ponto do endereço pede confirmação extra.</summary>
    public static Error PinFar(int meters) =>
        Error.Validation("geo.pin_far", $"O ponto marcado está a {meters} m do endereço digitado. Confirme que é aí mesmo.");
}

public enum CityStatus
{
    PreLaunch,
    Open,
    Paused,
}

public sealed record CityOpened(Guid CityId, string Name, string State) : DomainEvent;

public sealed record CityPaused(Guid CityId) : DomainEvent;

/// <summary>Cidade atendida (RN-GEO-03): Pré-lançamento → Aberta ↔ Pausada.</summary>
public sealed class ServiceCity : AggregateRoot<Guid>
{
    public static readonly IReadOnlyList<string> DefaultVerticals = ["delivery", "stores", "classifieds"];

    private ServiceCity()
    {
    }

    private ServiceCity(Guid id)
        : base(id)
    {
    }

    public string Name { get; private set; } = string.Empty;

    public string State { get; private set; } = string.Empty;

    public string IbgeCode { get; private set; } = string.Empty;

    /// <summary>"nome sem acento em minúsculas|UF" — busca por nome vinda do endereço da loja.</summary>
    public string Key { get; private set; } = string.Empty;

    public CityStatus Status { get; private set; }

    public string TimeZone { get; private set; } = "America/Sao_Paulo";

    public List<string> Verticals { get; private set; } = [];

    public Point Center { get; private set; } = null!;

    public MultiPolygon Boundary { get; private set; } = null!;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? OpenedAt { get; private set; }

    public static string KeyOf(string name, string state) =>
        $"{Normalize.RemoveDiacritics(name.Trim()).ToLowerInvariant()}|{state.Trim().ToUpperInvariant()}";

    /// <summary>Limite: polígono informado ou, sem ele, círculo de <paramref name="radiusKm"/> em volta do centro.</summary>
    public static Result<ServiceCity> Create(string name, string state, string ibgeCode, double latitude, double longitude, double? radiusKm, IReadOnlyList<double[]>? boundary, DateTimeOffset now)
    {
        name = name?.Trim() ?? string.Empty;
        state = state?.Trim().ToUpperInvariant() ?? string.Empty;
        ibgeCode = Normalize.DigitsOnly(ibgeCode);
        if (name.Length is < 2 or > 80 || state.Length != 2 || !state.All(char.IsAsciiLetterUpper) || ibgeCode.Length != 7)
        {
            return GeoErrors.InvalidCity;
        }

        if (!Spatial.IsValidCoordinate(latitude, longitude))
        {
            return GeoErrors.InvalidCoordinate;
        }

        var center = Spatial.Point(latitude, longitude);
        Geometry? area = boundary is { Count: > 0 } ? Spatial.Polygon(boundary) : radiusKm is >= 1 and <= 60 ? Spatial.Circle(center, radiusKm.Value * 1000) : null;
        if (area is null || !area.Contains(center))
        {
            return GeoErrors.InvalidBoundary;
        }

        return new ServiceCity(Ids.New())
        {
            Name = name,
            State = state,
            IbgeCode = ibgeCode,
            Key = KeyOf(name, state),
            Status = CityStatus.PreLaunch,
            Verticals = [.. DefaultVerticals],
            Center = center,
            Boundary = Spatial.AsMulti(area),
            CreatedAt = now,
        };
    }

    public Result Open(DateTimeOffset now)
    {
        if (Status == CityStatus.Open)
        {
            return GeoErrors.InvalidTransition;
        }

        Status = CityStatus.Open;
        OpenedAt ??= now;
        Raise(new CityOpened(Id, Name, State));
        return Result.Success();
    }

    public Result Pause()
    {
        if (Status != CityStatus.Open)
        {
            return GeoErrors.InvalidTransition;
        }

        Status = CityStatus.Paused;
        Raise(new CityPaused(Id));
        return Result.Success();
    }
}

/// <summary>Bairro da cidade (importado do IBGE/OSM, editável no backoffice). Base das faixas por bairro.</summary>
public sealed class Neighborhood : AggregateRoot<Guid>
{
    private Neighborhood()
    {
    }

    private Neighborhood(Guid id)
        : base(id)
    {
    }

    public Guid CityId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public MultiPolygon Area { get; private set; } = null!;

    public static Neighborhood Create(Guid cityId, string name, Geometry area) =>
        new(Ids.New()) { CityId = cityId, Name = name.Trim(), Area = Spatial.AsMulti(area) };

    public void Reshape(Geometry area) => Area = Spatial.AsMulti(area);
}

/// <summary>Endereço salvo do consumidor (dono = conta). O ponto confirmado no mapa é o que vale (RN-GEO-04).</summary>
public sealed class SavedAddress : AggregateRoot<Guid>
{
    public const int MaxPerAccount = 20;
    public const double FarPinMeters = 300;

    private SavedAddress()
    {
    }

    private SavedAddress(Guid id)
        : base(id)
    {
    }

    public Guid AccountId { get; private set; }

    public string? Label { get; private set; }

    public string ZipCode { get; private set; } = string.Empty;

    public string Street { get; private set; } = string.Empty;

    public string Number { get; private set; } = string.Empty;

    public string? Complement { get; private set; }

    public string? Reference { get; private set; }

    public string District { get; private set; } = string.Empty;

    public string City { get; private set; } = string.Empty;

    public string State { get; private set; } = string.Empty;

    public Guid? CityId { get; private set; }

    public Point Location { get; private set; } = null!;

    public DateTimeOffset CreatedAt { get; private set; }

    /// <param name="geocoded">Ponto do endereço digitado segundo o geocodificador (nulo se ele não achou).</param>
    /// <param name="confirmFarPin">O usuário confirmou o pino longe do endereço (RN-GEO-04).</param>
    public static Result<SavedAddress> Create(
        Guid accountId,
        string? label,
        Address address,
        double? latitude,
        double? longitude,
        Point? geocoded,
        bool confirmFarPin,
        Guid? cityId,
        DateTimeOffset now)
    {
        if (latitude is not { } lat || longitude is not { } lng)
        {
            return GeoErrors.PinRequired;
        }

        if (!Spatial.IsValidCoordinate(lat, lng))
        {
            return GeoErrors.InvalidCoordinate;
        }

        label = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
        if (label is { Length: > 40 })
        {
            return GeoErrors.InvalidLabel;
        }

        var pin = Spatial.Point(lat, lng);
        if (geocoded is not null && !confirmFarPin)
        {
            var meters = Spatial.DistanceMeters(pin, geocoded);
            if (meters > FarPinMeters)
            {
                return GeoErrors.PinFar((int)Math.Round(meters));
            }
        }

        return new SavedAddress(Ids.New())
        {
            AccountId = accountId,
            Label = label,
            ZipCode = address.ZipCode,
            Street = address.Street,
            Number = address.Number,
            Complement = address.Complement,
            Reference = address.Reference,
            District = address.District,
            City = address.City,
            State = address.State,
            CityId = cityId,
            Location = pin,
            CreatedAt = now,
        };
    }
}

public enum BandKind
{
    Radius,
    Polygon,
    Neighborhoods,
}

/// <summary>Faixa pedida pela loja (antes de virar geometria).</summary>
public sealed record BandSpec(BandKind Kind, double? RadiusKm, IReadOnlyList<double[]>? Polygon, IReadOnlyList<Guid>? NeighborhoodIds, long FeeCents, int EtaMinutes);

/// <summary>Faixa da área de entrega: geometria materializada (círculo, polígono ou união de bairros), taxa e tempo.</summary>
public sealed class DeliveryBand : Entity<Guid>
{
    private DeliveryBand()
    {
    }

    internal DeliveryBand(Guid id)
        : base(id)
    {
    }

    public Guid AreaId { get; private set; }

    /// <summary>Copiado da área para a consulta "quem entrega aqui" ir direto ao índice espacial.</summary>
    public Guid SellerId { get; private set; }

    public int Position { get; private set; }

    public BandKind Kind { get; private set; }

    public int? RadiusMeters { get; private set; }

    public List<Guid> NeighborhoodIds { get; private set; } = [];

    public MultiPolygon Area { get; private set; } = null!;

    public long FeeCents { get; private set; }

    public int EtaMinutes { get; private set; }

    internal static DeliveryBand Create(Guid areaId, Guid sellerId, int position, BandKind kind, int? radiusMeters, List<Guid> neighborhoods, Geometry area, long fee, int eta) =>
        new(Ids.New())
        {
            AreaId = areaId,
            SellerId = sellerId,
            Position = position,
            Kind = kind,
            RadiusMeters = radiusMeters,
            NeighborhoodIds = neighborhoods,
            Area = Spatial.AsMulti(area),
            FeeCents = fee,
            EtaMinutes = eta,
        };
}

/// <summary>Área de entrega da loja (RN-GEO-05): até 5 faixas; a mais barata que contém o endereço vale.</summary>
public sealed class DeliveryArea : AggregateRoot<Guid>, IOwnedBySeller
{
    public const int MaxBands = 5;
    private readonly List<DeliveryBand> _bands = [];

    private DeliveryArea()
    {
    }

    private DeliveryArea(Guid id)
        : base(id)
    {
    }

    public Guid SellerId { get; private set; }

    /// <summary>Ponto da loja no mapa: centro das faixas por raio e origem da distância.</summary>
    public Point? Origin { get; private set; }

    public IReadOnlyList<DeliveryBand> Bands => _bands;

    public static DeliveryArea Create(Guid sellerId) => new(Ids.New()) { SellerId = sellerId };

    /// <param name="neighborhoods">Bairros da cidade da loja que a faixa pode usar, por id.</param>
    public Result Replace(double? originLatitude, double? originLongitude, IReadOnlyList<BandSpec> specs, IReadOnlyDictionary<Guid, Geometry> neighborhoods)
    {
        if (specs.Count > MaxBands)
        {
            return GeoErrors.TooManyBands;
        }

        Point? origin = null;
        if (originLatitude is { } lat && originLongitude is { } lng)
        {
            if (!Spatial.IsValidCoordinate(lat, lng))
            {
                return GeoErrors.InvalidCoordinate;
            }

            origin = Spatial.Point(lat, lng);
        }

        var bands = new List<DeliveryBand>();
        for (var i = 0; i < specs.Count; i++)
        {
            var spec = specs[i];
            if (spec.FeeCents is < 0 or > 10_000)
            {
                return GeoErrors.InvalidFee;
            }

            if (spec.EtaMinutes is < 5 or > 240)
            {
                return GeoErrors.InvalidEta;
            }

            switch (spec.Kind)
            {
                case BandKind.Radius:
                    if (origin is null)
                    {
                        return GeoErrors.OriginRequired;
                    }

                    if (spec.RadiusKm is not (>= 0.1 and <= 50))
                    {
                        return GeoErrors.InvalidRadius;
                    }

                    var meters = (int)Math.Round(spec.RadiusKm.Value * 1000);
                    bands.Add(DeliveryBand.Create(Id, SellerId, i, BandKind.Radius, meters, [], Spatial.Circle(origin, meters), spec.FeeCents, spec.EtaMinutes));
                    break;
                case BandKind.Polygon:
                    if (spec.Polygon is null || Spatial.Polygon(spec.Polygon) is not { } polygon)
                    {
                        return GeoErrors.InvalidPolygon;
                    }

                    bands.Add(DeliveryBand.Create(Id, SellerId, i, BandKind.Polygon, null, [], polygon, spec.FeeCents, spec.EtaMinutes));
                    break;
                default:
                    var ids = spec.NeighborhoodIds?.Distinct().ToList() ?? [];
                    if (ids.Count == 0 || ids.Any(id => !neighborhoods.ContainsKey(id)))
                    {
                        return GeoErrors.InvalidBandNeighborhoods;
                    }

                    var union = UnaryUnionOp.Union(ids.Select(id => neighborhoods[id]).ToList());
                    bands.Add(DeliveryBand.Create(Id, SellerId, i, BandKind.Neighborhoods, null, ids, union, spec.FeeCents, spec.EtaMinutes));
                    break;
            }
        }

        Origin = origin;
        _bands.Clear();
        _bands.AddRange(bands);
        return Result.Success();
    }
}

/// <summary>"Avise-me quando chegar" (RN-GEO-06): só com consentimento explícito; sai pelo token do aviso.</summary>
public sealed class WaitlistEntry : AggregateRoot<Guid>
{
    public const string ConsentVersion = "waitlist-v1";

    private WaitlistEntry()
    {
    }

    private WaitlistEntry(Guid id)
        : base(id)
    {
    }

    public Guid? CityId { get; private set; }

    public string? CityName { get; private set; }

    public string? State { get; private set; }

    /// <summary>Celular (E.164 sem "+") ou e-mail em minúsculas.</summary>
    public string Contact { get; private set; } = string.Empty;

    public string Consent { get; private set; } = ConsentVersion;

    public string OptOutToken { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? OptedOutAt { get; private set; }

    /// <summary>Contato normalizado, ou nulo se não for celular nem e-mail.</summary>
    public static string? NormalizeContact(string? contact)
    {
        if (string.IsNullOrWhiteSpace(contact))
        {
            return null;
        }

        if (contact.Contains('@'))
        {
            return Email.Create(contact) is { IsSuccess: true } email ? email.Value.Value : null;
        }

        return Phone.Create(contact) is { IsSuccess: true, Value.IsMobile: true } phone ? phone.Value.Value : null;
    }

    public static Result<WaitlistEntry> Create(Guid? cityId, string? cityName, string? state, string? contact, bool consent, DateTimeOffset now)
    {
        if (!consent)
        {
            return GeoErrors.ConsentRequired;
        }

        if (NormalizeContact(contact) is not { } normalized)
        {
            return GeoErrors.InvalidContact;
        }

        return new WaitlistEntry(Ids.New())
        {
            CityId = cityId,
            CityName = string.IsNullOrWhiteSpace(cityName) ? null : cityName.Trim()[..Math.Min(cityName.Trim().Length, 80)],
            State = string.IsNullOrWhiteSpace(state) ? null : state.Trim().ToUpperInvariant()[..Math.Min(state.Trim().Length, 2)],
            Contact = normalized,
            OptOutToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
            CreatedAt = now,
        };
    }

    public void OptOut(DateTimeOffset now) => OptedOutAt ??= now;
}
