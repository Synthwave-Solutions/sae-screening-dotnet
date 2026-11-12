using System.Text;
using Sae.Screening.Core.Documents;
using Sae.Screening.Core.Domain;

namespace Sae.Screening.Spatial.Tests;

public class IntakeTests
{
    [Fact]
    public void KmlNearUpingtonIsAbout12HectaresInUtm34South()
    {
        var r = IntakeTriage.Check(Fixtures.Fields(), new("site.kml", Fixtures.Kml));
        Assert.Empty(r.Missing);
        Assert.InRange(r.AreaHa!.Value, 10, 14);
        Assert.Equal("EPSG:32734", r.Crs);
        Assert.StartsWith("POLYGON", r.SiteWkt);
        Assert.Null(r.Problem);
    }

    [Fact]
    public void A_point_is_fine_for_a_rooftop_but_not_for_a_ground_mount() // R-007
    {
        var f = Fixtures.Fields();
        f["screening_type"] = "rooftop";
        var roof = IntakeTriage.Check(f, new("pin.kml", Fixtures.PointKml));
        Assert.Empty(roof.Missing);
        Assert.StartsWith("POINT", roof.SiteWkt);
        f["screening_type"] = "ground_mount";
        Assert.Contains(IntakeTriage.Check(f, new("pin.kml", Fixtures.PointKml)).Missing, m => m.Contains("polygon"));
    }

    [Fact]
    public void A_missing_contract_type_does_not_block_but_a_missing_footprint_does() // R-005
    {
        var f = Fixtures.Fields();
        f.Remove("contract_type");
        f.Remove("project_description");
        Assert.Empty(IntakeTriage.Check(f, new("site.kml", Fixtures.Kml)).Missing);
        f.Remove("footprint");
        Assert.Equal(["footprint"], IntakeTriage.Check(f, new("site.kml", Fixtures.Kml)).Missing);
    }

    [Fact] // review: an unclosed or self-intersecting ring is missing information, never a crash
    public void A_broken_polygon_is_missing_information()
    {
        var bowtie = System.Text.Encoding.UTF8.GetBytes("""
            <kml xmlns="http://www.opengis.net/kml/2.2"><Placemark><Polygon><outerBoundaryIs><LinearRing><coordinates>
            21.25,-28.45,0 21.26,-28.46,0 21.26,-28.45,0 21.25,-28.46,0 21.25,-28.45,0
            </coordinates></LinearRing></outerBoundaryIs></Polygon></Placemark></kml>
            """);
        Assert.Contains(IntakeTriage.Check(Fixtures.Fields(), new("bowtie.kml", bowtie)).Missing, m => m.Contains("not valid"));
        var open = System.Text.Encoding.UTF8.GetBytes("""
            <kml xmlns="http://www.opengis.net/kml/2.2"><Placemark><Polygon><outerBoundaryIs><LinearRing><coordinates>
            21.25,-28.45,0 21.26,-28.45,0 21.26,-28.46,0
            </coordinates></LinearRing></outerBoundaryIs></Polygon></Placemark></kml>
            """);
        Assert.Contains(IntakeTriage.Check(Fixtures.Fields(), new("open.kml", open)).Missing, m => m.StartsWith("spatial_data"));
    }

    [Fact]
    public void APointUnreadableOrUnsupportedFileIsMissingInformation()
    {
        var point = IntakeTriage.Check(Fixtures.Fields(), new("p.kml", Fixtures.PointKml));
        Assert.Contains(point.Missing, m => m.Contains("polygon"));
        Assert.Contains("polygon", point.Problem);
        Assert.Contains(IntakeTriage.Check(Fixtures.Fields(), new("x.kml", Encoding.UTF8.GetBytes("not xml"))).Missing, m => m.StartsWith("spatial_data"));
        Assert.Contains(IntakeTriage.Check(Fixtures.Fields(), new("x.dwg", [1, 2])).Missing, m => m.Contains("unsupported"));
        Assert.Contains(IntakeTriage.Check(Fixtures.Fields(), null).Missing, m => m.StartsWith("spatial_data"));
    }

    [Fact]
    public void KmzIsUnzipped()
    {
        using var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            using var s = zip.CreateEntry("doc.kml").Open();
            s.Write(Fixtures.Kml);
        }
        var r = IntakeTriage.Check(Fixtures.Fields(), new("site.kmz", ms.ToArray()));
        Assert.Empty(r.Missing);
    }
}

public class DffeFactCheckReportTests
{
    private const string DffeText = """
        Agriculture Theme High
        Aquatic Biodiversity Theme Low
        Terrestrial Biodiversity Theme Very High
        Animal Species Theme Medium
        Specialist assessments identified
        1 Terrestrial Biodiversity Impact Assessment
        2 Agricultural Agro-Ecosystem Specialist Assessment
        """;

    [Fact]
    public void DffeParseAndDifferenceWithGis()
    {
        var (ratings, assessments) = DffeInterpreter.Parse(DffeText);
        Assert.Equal("Low", ratings["Aquatic Biodiversity Theme"]);
        Assert.Equal("Very High", ratings["Terrestrial Biodiversity Theme"]);
        Assert.Contains("Terrestrial Biodiversity Impact Assessment", assessments);
        var diffs = DffeInterpreter.Differences(ratings, [new SpatialFinding { Layer = "Wetlands", Result = "buffer_hit" }], LayerCatalogue.Load());
        Assert.Equal("Aquatic Biodiversity Theme", diffs.Single().Theme);
        Assert.Equal("no_report", DffeInterpreter.Run(null, null).Status);
    }

    [Fact]
    public void FactCheckCatchesAnUnsourcedSpatialFinding()
    {
        var s = new ScreeningState { Spatial = new SpatialResult("done", "v", [new SpatialFinding { Layer = "Wetlands", Result = "no_hit" }]) };
        var r = FactChecker.Run(s);
        Assert.Equal("fail", r.Status);
        Assert.Contains(r.Unsupported, u => u.Contains("Wetlands"));
        Assert.Equal("pass", FactChecker.Run(new ScreeningState()).Status);
    }

    [Fact]
    public void ReportIsAWordDocumentWithAllSectionsAndNeverNoGo()
    {
        var s = new ScreeningState
        {
            Fields = Fixtures.Fields(),
            Compliance = new ComplianceSummary("clear", "", 0, 0, [], new Dictionary<string, string> { ["Annexure A"] = "v1" },
                "2026-11-10", "ppa", true, "2026-11-10T12:00:00", "https://sp/04 Compliance/Compliance and KYC check.docx"),
            Spatial = new SpatialResult("stub", "draft", []),
        };
        var r = ReportComposer.Compose(s);
        var text = TextExtract.ToText(r.Docx, "r.docx");
        Assert.All(ReportComposer.Sections, h => Assert.Contains(h, text));
        Assert.Contains("Compliance and KYC check (annex)", text);
        Assert.Equal("conditional", r.Outcome);
        Assert.Contains(r.Reasons, x => x.Contains("has not run"));

        s.Spatial = new SpatialResult("done", "v", [new SpatialFinding { Layer = "Wetlands", Result = "no_hit", Source = "SANBI", SourceDate = "2026" }]);
        Assert.Equal("go", ReportComposer.Compose(s).Outcome);
        s.Exco = new ExcoDecision("exception", "EXCO member", "2026-11-10", "tenant", "slack");
        Assert.Equal("conditional", ReportComposer.Compose(s).Outcome);
    }
}
