using NetTopologySuite.Geometries;
using ProjNet.CoordinateSystems;
using ProjNet.CoordinateSystems.Transformations;

namespace Sae.Screening.Spatial;

/// <summary>
/// WGS84 to the UTM zone of the site (metres, so buffers and areas are honest), and reprojection of layers
/// from the WKT in their .prj file. ProjNet does the maths; NetTopologySuite holds the geometry.
/// </summary>
public static class Projection
{
    private static readonly CoordinateTransformationFactory Factory = new();
    private static readonly CoordinateSystemFactory CsFactory = new();

    /// <summary>The UTM zone that contains the centroid of a WGS84 geometry, with its EPSG code (326xx north, 327xx south).</summary>
    public static (ProjectedCoordinateSystem Cs, string Epsg) UtmFor(Geometry wgs84)
    {
        var c = wgs84.Centroid.Coordinate;
        var zone = Math.Clamp((int)Math.Floor((c.X + 180) / 6) + 1, 1, 60);
        var north = c.Y >= 0;
        return (ProjectedCoordinateSystem.WGS84_UTM(zone, north), $"EPSG:{(north ? 32600 : 32700) + zone}");
    }

    public static ProjectedCoordinateSystem UtmFromEpsg(string epsg)
    {
        var code = int.Parse(epsg.Replace("EPSG:", "", StringComparison.OrdinalIgnoreCase));
        return code is >= 32601 and <= 32660 ? ProjectedCoordinateSystem.WGS84_UTM(code - 32600, true)
             : code is >= 32701 and <= 32760 ? ProjectedCoordinateSystem.WGS84_UTM(code - 32700, false)
             : throw new ArgumentException($"{epsg} is not a WGS84 UTM zone");
    }

    public static (Geometry Metric, string Epsg) ToMetric(Geometry wgs84)
    {
        var (cs, epsg) = UtmFor(wgs84);
        return (Transform(wgs84, GeographicCoordinateSystem.WGS84, cs), epsg);
    }

    public static Geometry Transform(Geometry g, CoordinateSystem from, CoordinateSystem to)
    {
        var mt = Factory.CreateFromCoordinateSystems(from, to).MathTransform;
        var copy = g.Copy();
        copy.Apply(new ReprojectFilter(mt));
        copy.GeometryChanged();
        return copy;
    }

    public static Geometry Transform(Geometry g, CoordinateSystem from, string utmEpsg) => Transform(g, from, UtmFromEpsg(utmEpsg));

    /// <summary>The coordinate system in a .prj file; WGS84 when there is none.</summary>
    public static CoordinateSystem FromPrj(string? wkt) =>
        string.IsNullOrWhiteSpace(wkt) ? GeographicCoordinateSystem.WGS84 : CsFactory.CreateFromWkt(wkt);

    private sealed class ReprojectFilter(MathTransform mt) : ICoordinateSequenceFilter
    {
        public bool Done => false;
        public bool GeometryChanged => true;

        public void Filter(CoordinateSequence seq, int i)
        {
            var (x, y) = mt.Transform(seq.GetX(i), seq.GetY(i));
            seq.SetX(i, x);
            seq.SetY(i, y);
        }
    }
}
