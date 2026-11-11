using NetTopologySuite.Features;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO.Esri;
using ProjNet.CoordinateSystems;

namespace Sae.Screening.Spatial.Tests;

public class ShapefileTests
{
    [Fact]
    public async Task ShapefileRoundTripIsReprojectedAndFilteredToTheSite()
    {
        var root = Directory.CreateTempSubdirectory("layers");
        try
        {
            var gf = new GeometryFactory();
            // a wetland in WGS84 just east of the Upington site, and one far away
            Geometry Rect(double x0, double y0, double x1, double y1) => gf.ToGeometry(new Envelope(x0, x1, y0, y1));
            var near = new Feature(Rect(21.2552, -28.4530, 21.2560, -28.4500), new AttributesTable { { "type", "seep" } });
            var far = new Feature(Rect(22.5, -29.5, 22.6, -29.4), new AttributesTable { { "type", "pan" } });
            var shp = Path.Combine(root.FullName, "wetlands.shp");
            Shapefile.WriteAllFeatures([near, far], shp);
            File.WriteAllText(Path.ChangeExtension(shp, ".prj"), GeographicCoordinateSystem.WGS84.WKT);

            var cat = LayerCatalogue.Load().Clone();
            foreach (var e in cat.Layers) { e.BufferM = 500; e.HitRule = "flag"; e.Attribute = "type"; e.Source = "t"; e.SourceDate = "2026"; }
            cat.Layers.Single(e => e.Id == "wetlands").File = "wetlands.shp";

            var wkt = IntakeTriage.Check(Fixtures.Fields(), new("site.kml", Fixtures.Kml)).SiteWkt!;
            var (site, epsg) = Projection.ToMetric(new NetTopologySuite.IO.WKTReader().Read(wkt));
            var extent = site.EnvelopeInternal.Copy();
            extent.ExpandBy(1500);
            var layers = await new ShapefileLayerSource(root.FullName).LoadAsync(cat, extent, epsg);

            Assert.NotNull(layers);
            Assert.Single(layers!["wetlands"]); // the far feature is filtered out
            var w = new SpatialService(null).Run(site, "ground_mount", cat, layers).Findings.Single(f => f.Layer == "Wetlands");
            Assert.Equal("buffer_hit", w.Result);
            Assert.InRange(w.DistanceM!.Value, 100, 250);
            Assert.Equal("seep", w.Attributes.Single()["type"]);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task NoLayerFolderMeansAStub() =>
        Assert.Null(await new ShapefileLayerSource("/no/such/folder").LoadAsync(LayerCatalogue.Load(), new Envelope(0, 1, 0, 1), "EPSG:32734"));
}
