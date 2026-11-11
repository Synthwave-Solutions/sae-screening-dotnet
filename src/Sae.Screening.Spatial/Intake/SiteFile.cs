using System.IO.Compression;
using System.Xml.Linq;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Union;

namespace Sae.Screening.Spatial;

/// <summary>The site from the request file: KML, KMZ, or a zipped shapefile. Polygons are unioned; a point stays a point.</summary>
public static class SiteFile
{
    private static readonly GeometryFactory Gf = new();

    public static Geometry Parse(byte[] data, string fileName)
    {
        var name = fileName.ToLowerInvariant();
        if (name.EndsWith(".kml") || name.EndsWith(".kmz")) return ParseKml(data, fileName);
        if (name.EndsWith(".zip")) return ParseZippedShapefile(data);
        throw new FormatException($"unsupported spatial file {fileName}: send KML, KMZ or a zipped shapefile");
    }

    public static Geometry ParseKml(byte[] data, string fileName = "site.kml")
    {
        if (fileName.EndsWith(".kmz", StringComparison.OrdinalIgnoreCase) || (data.Length > 1 && data[0] == 'P' && data[1] == 'K'))
        {
            using var zip = new ZipArchive(new MemoryStream(data));
            var entry = zip.Entries.First(e => e.FullName.EndsWith(".kml", StringComparison.OrdinalIgnoreCase));
            using var s = entry.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            data = ms.ToArray();
        }
        var doc = XDocument.Parse(System.Text.Encoding.UTF8.GetString(data));
        var polys = new List<Polygon>();
        foreach (var poly in doc.Descendants().Where(e => e.Name.LocalName == "Polygon"))
        {
            var outer = poly.Descendants().First(e => e.Name.LocalName == "outerBoundaryIs").Descendants().First(e => e.Name.LocalName == "coordinates");
            var holes = poly.Descendants().Where(e => e.Name.LocalName == "innerBoundaryIs")
                .Select(i => Gf.CreateLinearRing(Coords(i.Descendants().First(e => e.Name.LocalName == "coordinates").Value))).ToArray();
            polys.Add(Gf.CreatePolygon(Gf.CreateLinearRing(Coords(outer.Value)), holes));
        }
        if (polys.Count > 0) return polys.Count == 1 ? polys[0] : CascadedPolygonUnion.Union(polys.Cast<Geometry>().ToList());
        var pt = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Point")?.Descendants().FirstOrDefault(e => e.Name.LocalName == "coordinates");
        if (pt != null) return Gf.CreatePoint(Coords(pt.Value)[0]);
        throw new FormatException("no Polygon or Point found in the KML");
    }

    private static Geometry ParseZippedShapefile(byte[] data)
    {
        var dir = Directory.CreateTempSubdirectory("site-shp");
        try
        {
            new ZipArchive(new MemoryStream(data)).ExtractToDirectory(dir.FullName);
            var shp = Directory.GetFiles(dir.FullName, "*.shp", SearchOption.AllDirectories).FirstOrDefault()
                      ?? throw new FormatException("no .shp file in the zip");
            var prj = Path.ChangeExtension(shp, ".prj");
            var cs = Projection.FromPrj(File.Exists(prj) ? File.ReadAllText(prj) : null);
            var geoms = NetTopologySuite.IO.Esri.Shapefile.ReadAllGeometries(shp)
                .Select(g => Projection.Transform(g, cs, ProjNet.CoordinateSystems.GeographicCoordinateSystem.WGS84)).ToList();
            if (geoms.Count == 0) throw new FormatException("the shapefile has no features");
            return geoms.All(g => g is Polygon or MultiPolygon) ? CascadedPolygonUnion.Union(geoms) : geoms[0];
        }
        finally { dir.Delete(true); }
    }

    private static Coordinate[] Coords(string text) =>
        text.Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Split(','))
            .Select(p => new Coordinate(double.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture),
                                        double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture)))
            .ToArray();
}
