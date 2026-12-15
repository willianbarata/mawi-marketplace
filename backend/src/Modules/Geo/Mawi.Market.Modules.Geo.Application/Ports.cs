using System.Text.Json;
using Mawi.Market.Modules.Geo.Domain;
using NetTopologySuite.Geometries;

namespace Mawi.Market.Modules.Geo.Application;

/// <summary>Persistência do schema geo.</summary>
public interface IGeoStore
{
    Task<ServiceCity?> GetCityAsync(Guid id, CancellationToken cancellationToken);

    Task<ServiceCity?> FindCityByKeyAsync(string key, CancellationToken cancellationToken);

    Task<bool> CityExistsAsync(string key, string ibgeCode, CancellationToken cancellationToken);

    Task<IReadOnlyList<ServiceCity>> ListCitiesAsync(CancellationToken cancellationToken);

    /// <summary>Cidade cujo limite contém o ponto (índice espacial).</summary>
    Task<ServiceCity?> ResolveCityAsync(Point point, CancellationToken cancellationToken);

    void Add(ServiceCity city);

    Task<IReadOnlyList<Neighborhood>> ListNeighborhoodsAsync(Guid cityId, CancellationToken cancellationToken);

    void Add(Neighborhood neighborhood);

    void Remove(Neighborhood neighborhood);

    Task<IReadOnlyList<SavedAddress>> ListAddressesAsync(Guid accountId, CancellationToken cancellationToken);

    Task<SavedAddress?> GetAddressAsync(Guid id, Guid accountId, CancellationToken cancellationToken);

    void Add(SavedAddress address);

    void Remove(SavedAddress address);

    /// <summary>Área da loja do contexto (filtro por vendedor do DbContext).</summary>
    Task<DeliveryArea?> GetMyAreaAsync(CancellationToken cancellationToken);

    void Add(DeliveryArea area);

    /// <summary>Faixa mais barata da loja que contém o ponto (RN-GEO-05), ou nula.</summary>
    Task<DeliveryBand?> BestBandAsync(Guid sellerId, Point point, CancellationToken cancellationToken);

    /// <summary>Origem da área da loja (para a distância), se marcada.</summary>
    Task<Point?> OriginOfAsync(Guid sellerId, CancellationToken cancellationToken);

    /// <summary>Lojas com alguma faixa que contém o ponto (CA-GEO-04; base da busca "entrega aqui").</summary>
    Task<IReadOnlyList<Guid>> SellersDeliveringToAsync(Point point, CancellationToken cancellationToken);

    Task<WaitlistEntry?> FindWaitlistAsync(string contact, Guid? cityId, string? cityName, CancellationToken cancellationToken);

    Task<WaitlistEntry?> FindWaitlistByTokenAsync(string token, CancellationToken cancellationToken);

    void Add(WaitlistEntry entry);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>Endereço como o usuário digitou, para geocodificar.</summary>
public sealed record AddressQuery(string Street, string Number, string District, string City, string State, string ZipCode);

public sealed record GeoPoint(double Latitude, double Longitude);

/// <summary>Geocodificação (ADR-004: Google na produção, ainda não contratado). Nulo quando não acha.</summary>
public interface IGeocoder
{
    Task<GeoPoint?> GeocodeAsync(AddressQuery query, CancellationToken cancellationToken);
}

public sealed record AddressSuggestion(string Description, string Street, string District, string City, string State, string ZipCode, double Latitude, double Longitude);

/// <summary>Autocompletar endereço (ADR-004).</summary>
public interface IAddressAutocomplete
{
    Task<IReadOnlyList<AddressSuggestion>> SuggestAsync(string query, CancellationToken cancellationToken);
}

public sealed record CepResult(string ZipCode, string Street, string District, string City, string State, string? IbgeCode, double? Latitude, double? Longitude);

/// <summary>CEP por base própria/pública, antes de chamar o geocodificador pago (RN-GEO-07).</summary>
public interface ICepLookup
{
    Task<CepResult?> LookupAsync(string zipCode, CancellationToken cancellationToken);
}

/// <summary>Leitura de GeoJSON de bairros (FeatureCollection com Polygon/MultiPolygon e nome em "name", "nome" ou "NM_BAIRRO").</summary>
public static class NeighborhoodGeoJson
{
    private static readonly string[] NameProperties = ["name", "nome", "NM_BAIRRO", "NOME"];

    /// <summary>Pares nome → geometria; nulo se o arquivo não for válido.</summary>
    public static IReadOnlyList<(string Name, Geometry Area)>? Parse(string geoJson)
    {
        try
        {
            using var document = JsonDocument.Parse(geoJson);
            if (!document.RootElement.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var result = new List<(string, Geometry)>();
            foreach (var feature in features.EnumerateArray())
            {
                var name = NameProperties
                    .Select(p => feature.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object && props.TryGetProperty(p, out var v) ? v.GetString() : null)
                    .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
                if (name is null || !feature.TryGetProperty("geometry", out var geometry))
                {
                    return null;
                }

                var type = geometry.GetProperty("type").GetString();
                var coordinates = geometry.GetProperty("coordinates");
                Geometry? area = type switch
                {
                    "Polygon" => ReadPolygon(coordinates),
                    "MultiPolygon" => Spatial.Factory.CreateMultiPolygon(coordinates.EnumerateArray().Select(ReadPolygon).OfType<Polygon>().ToArray()),
                    _ => null,
                };
                if (area is null || area.IsEmpty || !area.IsValid)
                {
                    return null;
                }

                result.Add((name.Trim(), area));
            }

            return result.Count == 0 || result.Select(r => r.Item1.ToUpperInvariant()).Distinct().Count() != result.Count ? null : result;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    private static Polygon? ReadPolygon(JsonElement rings)
    {
        var linear = rings.EnumerateArray()
            .Select(ring => ring.EnumerateArray().Select(p => new Coordinate(p[0].GetDouble(), p[1].GetDouble())).ToArray())
            .Where(c => c.Length >= 4)
            .Select(c => Spatial.Factory.CreateLinearRing(c))
            .ToList();
        return linear.Count == 0 ? null : Spatial.Factory.CreatePolygon(linear[0], linear.Skip(1).ToArray());
    }
}
