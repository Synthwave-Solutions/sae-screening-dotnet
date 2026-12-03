using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sae.Screening.Dffe;

/// <summary>
/// A site polygon in WGS84 (longitude, latitude). One or more polygons, each with an outer ring and optional holes,
/// so a multi-part farm portion works too. Built from WKT (the screening state keeps the site as WKT) or GeoJSON.
/// </summary>
public sealed partial class GeoPolygon
{
    /// <summary>Each ring is a closed list of (lon, lat). Outer rings and holes; ArcGIS works out which is which.</summary>
    public IReadOnlyList<IReadOnlyList<(double Lon, double Lat)>> Rings { get; }

    public GeoPolygon(IEnumerable<IEnumerable<(double Lon, double Lat)>> rings)
    {
        var list = new List<IReadOnlyList<(double, double)>>();
        foreach (var r in rings)
        {
            var ring = r.ToList();
            if (ring.Count < 3) throw new ArgumentException("A ring needs at least three points.");
            if (ring[0] != ring[^1]) ring.Add(ring[0]);
            foreach (var (lon, lat) in ring)
                if (lon is < 10 or > 45 || lat is < -50 or > -15)
                    throw new ArgumentException($"Point ({lon}, {lat}) is outside South Africa: expected WGS84 longitude, latitude.");
            list.Add(ring);
        }
        if (list.Count == 0) throw new ArgumentException("The polygon has no rings.");
        Rings = list;
    }

    public static GeoPolygon FromRing(params (double Lon, double Lat)[] ring) => new([ring]);

    [GeneratedRegex(@"\(([^()]+)\)")]
    private static partial Regex RingText();

    /// <summary>POLYGON or MULTIPOLYGON WKT in WGS84 (x = longitude).</summary>
    public static GeoPolygon FromWkt(string wkt)
    {
        var head = wkt.TrimStart().ToUpperInvariant();
        if (!head.StartsWith("POLYGON") && !head.StartsWith("MULTIPOLYGON"))
            throw new ArgumentException("Only POLYGON or MULTIPOLYGON WKT is supported (a point site needs a buffer first).");
        var rings = RingText().Matches(wkt).Select(m => m.Groups[1].Value.Split(',').Select(p =>
        {
            var xy = p.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return (double.Parse(xy[0], CultureInfo.InvariantCulture), double.Parse(xy[1], CultureInfo.InvariantCulture));
        }));
        return new GeoPolygon(rings);
    }

    /// <summary>A GeoJSON Polygon, MultiPolygon, Feature or FeatureCollection (all polygon parts are combined).</summary>
    public static GeoPolygon FromGeoJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var rings = new List<List<(double, double)>>();
        Collect(doc.RootElement, rings);
        return new GeoPolygon(rings);
    }

    private static void Collect(JsonElement e, List<List<(double, double)>> rings)
    {
        switch (e.GetProperty("type").GetString())
        {
            case "FeatureCollection":
                foreach (var f in e.GetProperty("features").EnumerateArray()) Collect(f, rings);
                break;
            case "Feature":
                Collect(e.GetProperty("geometry"), rings);
                break;
            case "Polygon":
                rings.AddRange(e.GetProperty("coordinates").EnumerateArray().Select(Ring));
                break;
            case "MultiPolygon":
                foreach (var poly in e.GetProperty("coordinates").EnumerateArray())
                    rings.AddRange(poly.EnumerateArray().Select(Ring));
                break;
            default:
                throw new ArgumentException("Only polygon geometry is supported.");
        }
    }

    private static List<(double, double)> Ring(JsonElement ring) =>
        ring.EnumerateArray().Select(p => (p[0].GetDouble(), p[1].GetDouble())).ToList();

    /// <summary>The ArcGIS JSON geometry (rings, WGS84) used in query and geoprocessing calls.</summary>
    public string ToEsriJson()
    {
        var sb = new StringBuilder("{\"rings\":[");
        sb.AppendJoin(',', Rings.Select(r => "[" + string.Join(',', r.Select(p =>
            string.Create(CultureInfo.InvariantCulture, $"[{p.Lon},{p.Lat}]"))) + "]"));
        sb.Append("],\"spatialReference\":{\"wkid\":4326}}");
        return sb.ToString();
    }

    /// <summary>A feature set with this polygon, the input shape of the ExtractMethodologyLayers task.</summary>
    public string ToEsriFeatureSet() =>
        "{\"geometryType\":\"esriGeometryPolygon\",\"spatialReference\":{\"wkid\":4326},\"fields\":[],\"features\":[{\"geometry\":"
        + ToEsriJson() + ",\"attributes\":{}}]}";
}
