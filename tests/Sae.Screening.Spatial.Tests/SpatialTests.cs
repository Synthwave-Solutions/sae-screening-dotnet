using NetTopologySuite.Geometries;
using Sae.Screening.Core.Domain;

namespace Sae.Screening.Spatial.Tests;

public class SpatialTests
{
    private static readonly GeometryFactory Gf = new();
    private static Geometry Box(double x0, double y0, double x1, double y1) => Gf.ToGeometry(new Envelope(x0, x1, y0, y1));
    private static LayerFeature Feat(Geometry g, params (string K, string? V)[] attrs) =>
        (g, attrs.ToDictionary(a => a.K, a => a.V));

    private static LayerCatalogue Configured(Action<LayerCatalogue>? tweak = null)
    {
        var cat = LayerCatalogue.Load().Clone();
        foreach (var e in cat.Layers)
        {
            e.BufferM = 500; e.HitRule = "flag"; e.Attribute = "type"; e.Rooftop = "applies"; e.Source = "test"; e.SourceDate = "2026";
        }
        tweak?.Invoke(cat);
        return cat;
    }

    private static LayerEntry Layer(LayerCatalogue c, string id) => c.Layers.Single(e => e.Id == id);
    private static readonly SpatialService Service = new(null);
    private static Dictionary<string, IReadOnlyList<LayerFeature>> Layers(params (string Id, LayerFeature[] F)[] ls) =>
        ls.ToDictionary(l => l.Id, l => (IReadOnlyList<LayerFeature>)l.F);

    [Fact]
    public void DraftCatalogueNeverGuessesABuffer()
    {
        var r = Service.Run(Box(0, 0, 100, 100), "ground_mount", LayerCatalogue.Load(), Layers());
        Assert.Equal(15, r.Findings.Count);
        Assert.All(r.Findings, f => { Assert.Equal("not_configured", f.Result); Assert.True(f.NeedsHuman); });
    }

    [Fact]
    public void BufferHitRecordsWhatItReadAndApplied()
    {
        var wetland = Feat(Box(300, 0, 400, 100), ("type", "seep")); // 200 m away, inside the 500 m buffer
        var r = Service.Run(Box(0, 0, 100, 100), "ground_mount", Configured(), Layers(("wetlands", [wetland])));
        var w = r.Findings.Single(f => f.Layer == "Wetlands");
        Assert.Equal("buffer_hit", w.Result);
        Assert.Equal(200.0, w.DistanceM);
        Assert.Equal(500, w.BufferM);
        Assert.Equal("seep", w.Attributes.Single()["type"]);
        Assert.True(w.NeedsHuman);
        Assert.All(r.Findings.Where(f => f.Layer != "Wetlands"), f => Assert.Equal("layer_missing", f.Result));
    }

    [Fact]
    public void RooftopMarksNotApplicableByRule()
    {
        var cat = Configured(c => Layer(c, "wetlands").Rooftop = "not_applicable");
        var r = Service.Run(Box(0, 0, 10, 10), "rooftop", cat, Layers());
        Assert.Equal("not_applicable", r.Findings.Single(f => f.Layer == "Wetlands").Result);
    }

    [Fact]
    public void APointIsNotASite() =>
        Assert.Throws<SiteGeometryException>(() => Service.Run(Gf.CreatePoint(new Coordinate(0, 0)), "ground_mount", LayerCatalogue.Load(), Layers()));

    [Fact]
    public void Session3BuffersAreInTheCatalogueAndNothingElseIsGuessed()
    {
        var c = LayerCatalogue.Load();
        Assert.Equal(100, Layer(c, "rivers").BufferM);
        Assert.Equal(500, Layer(c, "wetlands").BufferM);
        Assert.Equal(30000, Layer(c, "cumulative").BufferM);
        Assert.Null(Layer(c, "rivers").HitRule);
        Assert.Equal("provinces", c.ProvinceLayer);
    }

    [Fact]
    public void ProvinceFilesOnlyApplyInTheirProvince()
    {
        var cat = Configured(c =>
        {
            Layer(c, "cba").Scope = "province";
            Layer(c, "cba").Province = "Free State";
            c.Layers.Add(new LayerEntry { Id = "provinces", Name = "Provinces" });
        });
        var r = Service.Run(Box(0, 0, 100, 100), "ground_mount", cat,
            Layers(("provinces", [Feat(Box(-1000, -1000, 1000, 1000), ("province", "Northern Cape"))])));
        var cba = r.Findings.Single(f => f.Layer == "Critical biodiversity areas");
        Assert.Equal("not_applicable", cba.Result);
        Assert.Contains("Northern Cape", cba.Reason);
        Assert.DoesNotContain(r.Findings, f => f.Layer == "Provinces");
    }

    [Fact]
    public void AttributeRulesSetTheRiskAndAHighRiskIsAnOnSiteCheckNotAStop()
    {
        var cat = Configured(c =>
        {
            var e = Layer(c, "cba");
            e.HitRule = "note"; e.Attribute = "category";
            e.AttributeRules = new() { ["CBA 1"] = "high", ["Degraded"] = "negligible" };
        });
        var site = Box(0, 0, 100, 100);
        var high = Service.Run(site, "ground_mount", cat, Layers(("cba", [Feat(Box(50, 50, 150, 150), ("category", "CBA 1"))])));
        var low = Service.Run(site, "ground_mount", cat, Layers(("cba", [Feat(Box(50, 50, 150, 150), ("category", "Degraded"))])));
        var h = high.Findings.Single(f => f.Layer == "Critical biodiversity areas");
        var l = low.Findings.Single(f => f.Layer == "Critical biodiversity areas");
        Assert.Equal("high", h.Risk); Assert.True(h.OnSiteCheck); Assert.True(h.NeedsHuman); Assert.Equal("site_hit", h.Result);
        Assert.Equal("negligible", l.Risk); Assert.False(l.OnSiteCheck); Assert.False(l.NeedsHuman);
        Assert.Equal("done", high.Status);
    }

    [Fact]
    public void SpatialFindingsDocument()
    {
        var cat = Configured(c =>
        {
            Layer(c, "cba").Attribute = "category";
            Layer(c, "cba").AttributeRules = new() { ["CBA 1"] = "high" };
        });
        var r = Service.Run(Box(0, 0, 100, 100), "ground_mount", cat, Layers(("cba", [Feat(Box(50, 50, 150, 150), ("category", "CBA 1"))])));
        var text = Sae.Screening.Core.Documents.TextExtract.ToText(SpatialDocument.Build(r, Fixtures.Fields()), "s.docx");
        Assert.Contains("Focus for an on-site investigation", text);
        Assert.Contains("Critical biodiversity areas | yes, on site", text);
        Assert.Contains("Appendix B", text);
    }

    [Fact]
    public async Task WithoutLayersTheServiceReturnsAStub()
    {
        var wkt = IntakeTriage.Check(Fixtures.Fields(), new("site.kml", Fixtures.Kml)).SiteWkt!;
        var r = await new SpatialService(new InMemoryLayerSource(null)).RunAsync(wkt, "ground_mount");
        Assert.Equal("stub", r.Status);
        Assert.Contains("layers have a buffer", r.Note);
    }

    [Fact]
    public async Task EndToEndFromKmlWithMetricLayers()
    {
        var wkt = IntakeTriage.Check(Fixtures.Fields(), new("site.kml", Fixtures.Kml)).SiteWkt!;
        var (site, _) = Projection.ToMetric(new NetTopologySuite.IO.WKTReader().Read(wkt));
        var e = site.EnvelopeInternal;
        var wetland = Feat(Box(e.MaxX + 150, e.MinY, e.MaxX + 250, e.MaxY), ("type", "seep"));
        var svc = new SpatialService(new InMemoryLayerSource(Layers(("wetlands", [wetland]))));
        var cat = LayerCatalogue.Load();
        var r = svc.Run(site, "ground_mount", Configured(), Layers(("wetlands", [wetland])));
        var w = r.Findings.Single(f => f.Layer == "Wetlands");
        Assert.Equal("buffer_hit", w.Result);
        Assert.InRange(w.DistanceM!.Value, 149, 151);
        Assert.NotNull(cat);
    }
}
