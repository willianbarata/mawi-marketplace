using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Mawi.Market.Modules.Geo.Application;
using Mawi.Market.Modules.Geo.Infrastructure.Persistence;
using Mawi.Market.SharedKernel.Time;
using Mawi.Market.SharedKernel.ValueObjects;

namespace Mawi.Market.Modules.Geo.Infrastructure;

/// <summary>
/// Mapas simulados para desenvolvimento e testes, enquanto o ADR-004 (Google para endereço) não é aprovado.
/// Conhece só as ruas fictícias da "Cidade Exemplo" (SP); fora dela, o CEP e o autocompletar não acham nada.
/// </summary>
public sealed class SimulatedMaps : IGeocoder, IAddressAutocomplete, ICepLookup
{
    public const string CityName = "Cidade Exemplo";
    public const string State = "SP";
    public const string IbgeCode = "3599999";
    public const double CenterLatitude = -22.3200;
    public const double CenterLongitude = -49.0700;

    /// <summary>Ruas da cidade fictícia: CEP, bairro e o ponto do número 1 (a numeração avança 1 m por número para o leste).</summary>
    public static readonly IReadOnlyList<(string Street, string District, string ZipCode, double Latitude, double Longitude)> Streets =
    [
        ("Rua das Flores", "Centro", "17010100", -22.3210, -49.0720),
        ("Avenida Brasil", "Centro", "17010200", -22.3180, -49.0690),
        ("Rua dos Ipês", "Jardim América", "17020100", -22.3050, -49.0600),
        ("Rua Sete de Setembro", "Vila Nova", "17030100", -22.3400, -49.0850),
        ("Avenida das Palmeiras", "Jardim Europa", "17040100", -22.3300, -49.0450),
        ("Rua do Comércio", "Centro", "17010300", -22.3230, -49.0680),
    ];

    public Task<GeoPoint?> GeocodeAsync(AddressQuery query, CancellationToken cancellationToken)
    {
        var street = Find(query.Street);
        if (street is { } s && Same(query.City, CityName))
        {
            var number = int.TryParse(Normalize.DigitsOnly(query.Number), out var n) ? Math.Min(n, 5000) : 1;
            // 1 grau de longitude ≈ 103 km nessa latitude.
            return Task.FromResult<GeoPoint?>(new GeoPoint(s.Latitude, Math.Round(s.Longitude + (number / 103_000.0), 6)));
        }

        return Task.FromResult<GeoPoint?>(null);
    }

    public Task<IReadOnlyList<AddressSuggestion>> SuggestAsync(string query, CancellationToken cancellationToken)
    {
        var q = Key(query);
        IReadOnlyList<AddressSuggestion> found = Streets
            .Where(s => Key(s.Street).Contains(q, StringComparison.Ordinal) || Key(s.District).Contains(q, StringComparison.Ordinal))
            .Take(5)
            .Select(s => new AddressSuggestion($"{s.Street} - {s.District}, {CityName} - {State}", s.Street, s.District, CityName, State, s.ZipCode, s.Latitude, s.Longitude))
            .ToList();
        return Task.FromResult(found);
    }

    public Task<CepResult?> LookupAsync(string zipCode, CancellationToken cancellationToken)
    {
        var s = Streets.FirstOrDefault(x => x.ZipCode == zipCode);
        return Task.FromResult(s.Street is null ? null : new CepResult(s.ZipCode, s.Street, s.District, CityName, State, IbgeCode, s.Latitude, s.Longitude));
    }

    private static (string Street, string District, string ZipCode, double Latitude, double Longitude)? Find(string street)
    {
        var key = Key(street);
        foreach (var s in Streets)
        {
            if (Key(s.Street) == key)
            {
                return s;
            }
        }

        return null;
    }

    private static bool Same(string a, string b) => Key(a) == Key(b);

    private static string Key(string value) => Normalize.RemoveDiacritics(value.Trim()).ToLowerInvariant();
}

/// <summary>Cache de 30 dias na frente do geocodificador (§6.5). Guarda também o "não achou".</summary>
internal sealed class CachedGeocoder(GeoDbContext db, IGeocoder inner, IClock clock) : IGeocoder
{
    private static readonly TimeSpan Ttl = TimeSpan.FromDays(30);

    public async Task<GeoPoint?> GeocodeAsync(AddressQuery query, CancellationToken cancellationToken)
    {
        var key = Hash(query);
        var now = clock.UtcNow;
        var cached = await db.GeocodeCache.SingleOrDefaultAsync(c => c.Query == key, cancellationToken);
        if (cached is not null && now - cached.CachedAt < Ttl)
        {
            return cached.Latitude is { } lat && cached.Longitude is { } lng ? new GeoPoint(lat, lng) : null;
        }

        var found = await inner.GeocodeAsync(query, cancellationToken);

        // Upsert: duas buscas iguais ao mesmo tempo não geram erro de chave duplicada (teste de carga).
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO geo.geocode_cache (query, latitude, longitude, cached_at) VALUES ({key}, {found?.Latitude}, {found?.Longitude}, {now})
            ON CONFLICT (query) DO UPDATE SET latitude = EXCLUDED.latitude, longitude = EXCLUDED.longitude, cached_at = EXCLUDED.cached_at
            """, cancellationToken);
        return found;
    }

    /// <summary>Hash do endereço normalizado: o texto do endereço não fica guardado no cache.</summary>
    private static string Hash(AddressQuery q)
    {
        var text = string.Join('|', q.Street, q.Number, q.District, q.City, q.State, q.ZipCode).ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Normalize.RemoveDiacritics(text))));
    }
}
