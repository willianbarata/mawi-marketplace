using NetTopologySuite;
using NetTopologySuite.Geometries;

namespace Mawi.Market.Modules.Geo.Domain;

/// <summary>
/// Geometria em WGS 84 (SRID 4326, X = longitude, Y = latitude). Distâncias em metros, em linha reta (F1, §5):
/// a rota real entra na F2 com OSRM (ADR-004).
/// </summary>
public static class Spatial
{
    public const int Srid = 4326;
    private const double EarthRadiusMeters = 6_371_008.8;

    public static readonly GeometryFactory Factory = NtsGeometryServices.Instance.CreateGeometryFactory(Srid);

    public static bool IsValidCoordinate(double latitude, double longitude) =>
        double.IsFinite(latitude) && double.IsFinite(longitude) && latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180;

    public static Point Point(double latitude, double longitude) => Factory.CreatePoint(new Coordinate(longitude, latitude));

    /// <summary>Distância em metros pela fórmula de haversine.</summary>
    public static double DistanceMeters(Point a, Point b)
    {
        var lat1 = ToRadians(a.Y);
        var lat2 = ToRadians(b.Y);
        var dLat = lat2 - lat1;
        var dLng = ToRadians(b.X - a.X);
        var h = (Math.Sin(dLat / 2) * Math.Sin(dLat / 2)) + (Math.Cos(lat1) * Math.Cos(lat2) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2));
        return 2 * EarthRadiusMeters * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    /// <summary>Círculo materializado como polígono (64 lados) para o índice espacial (CA-GEO-04).</summary>
    public static Polygon Circle(Point center, double radiusMeters, int segments = 64)
    {
        var coordinates = new Coordinate[segments + 1];
        var lat = ToRadians(center.Y);
        var lng = ToRadians(center.X);
        var angular = radiusMeters / EarthRadiusMeters;
        for (var i = 0; i < segments; i++)
        {
            var bearing = 2 * Math.PI * i / segments;
            var lat2 = Math.Asin((Math.Sin(lat) * Math.Cos(angular)) + (Math.Cos(lat) * Math.Sin(angular) * Math.Cos(bearing)));
            var lng2 = lng + Math.Atan2(Math.Sin(bearing) * Math.Sin(angular) * Math.Cos(lat), Math.Cos(angular) - (Math.Sin(lat) * Math.Sin(lat2)));
            coordinates[i] = new Coordinate(ToDegrees(lng2), ToDegrees(lat2));
        }

        coordinates[segments] = coordinates[0];
        return Factory.CreatePolygon(coordinates);
    }

    /// <summary>Polígono a partir de pares [longitude, latitude] (anel fechado ou não). Nulo se inválido.</summary>
    public static Polygon? Polygon(IReadOnlyList<double[]> ring)
    {
        if (ring.Count < 3 || ring.Any(p => p.Length < 2 || !IsValidCoordinate(p[1], p[0])))
        {
            return null;
        }

        var coordinates = ring.Select(p => new Coordinate(p[0], p[1])).ToList();
        if (!coordinates[0].Equals2D(coordinates[^1]))
        {
            coordinates.Add(coordinates[0]);
        }

        if (coordinates.Count < 4)
        {
            return null;
        }

        var polygon = Factory.CreatePolygon(coordinates.ToArray());
        return polygon.IsValid && polygon.Area > 0 ? polygon : null;
    }

    /// <summary>Anel externo como pares [longitude, latitude] (para as telas desenharem).</summary>
    public static double[][] Ring(Geometry geometry) =>
        (geometry is Polygon p ? p : geometry is MultiPolygon m && m.NumGeometries > 0 ? (Polygon)m.GetGeometryN(0) : null)?
            .ExteriorRing.Coordinates.Select(c => new[] { Math.Round(c.X, 6), Math.Round(c.Y, 6) }).ToArray() ?? [];

    /// <summary>Todos os anéis externos (multipolígono de bairros unidos).</summary>
    public static double[][][] Rings(Geometry geometry) =>
        Enumerable.Range(0, geometry.NumGeometries)
            .Select(i => geometry.GetGeometryN(i))
            .OfType<Polygon>()
            .Select(p => p.ExteriorRing.Coordinates.Select(c => new[] { Math.Round(c.X, 6), Math.Round(c.Y, 6) }).ToArray())
            .ToArray();

    /// <summary>Garante MultiPolygon (coluna única para círculo, polígono e união de bairros).</summary>
    public static MultiPolygon AsMulti(Geometry geometry)
    {
        var multi = geometry switch
        {
            MultiPolygon m => m,
            Polygon p => Factory.CreateMultiPolygon([p]),
            _ => Factory.CreateMultiPolygon(Enumerable.Range(0, geometry.NumGeometries).Select(geometry.GetGeometryN).OfType<Polygon>().ToArray()),
        };
        multi.SRID = Srid;
        return multi;
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180;

    private static double ToDegrees(double radians) => radians * 180 / Math.PI;
}
