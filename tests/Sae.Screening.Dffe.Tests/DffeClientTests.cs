using System.Net;
using System.Text;
using Sae.Screening.Core.Domain;
using Sae.Screening.Dffe;
using Sae.Screening.Spatial;

namespace Sae.Screening.Dffe.Tests;

/// <summary>Answers like the DFFE server, from captures of 17 November 2026 (trimmed).</summary>
internal sealed class FakeDffe : HttpMessageHandler
{
    public List<string> Calls { get; } = [];
    public int FailFirst { get; set; }

    private const string Methodology = """
    {"MethodologyObjects":[{"Name":"Solar PV","Description":"","RelativeMapServiceUrl":"https://x/server/rest/services/ScreeningMaps/SolarPV_Sensitivity_Layers/MapServer",
      "AbsoluteMapServiceUrl":"https://x/server/rest/services/ScreeningMaps/SolarPV_Original_Data/MapServer","Layers":[
      {"Id":1,"AgsLayerId":24,"Name":"Avian Combined Sensitivity","UseInReport":false,"CanDownload":false,"VersionNumber":275,"ThemeName":"Avian Theme"},
      {"Id":2,"AgsLayerId":40,"Name":"Terrestrial Biodiversity Combined Sensitivity","UseInReport":false,"CanDownload":false,"VersionNumber":275,"ThemeName":"Terrestrial Biodiversity Theme"},
      {"Id":3,"AgsLayerId":13,"Name":"Rivers","UseInReport":true,"CanDownload":true,"VersionNumber":274,"ThemeName":"Aquatic Biodiversity Theme"}]}]}
    """;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var url = req.RequestUri!.ToString();
        var body = req.Content is null ? "" : await req.Content.ReadAsStringAsync(ct);
        Calls.Add(url + " " + body);
        if (FailFirst > 0) { FailFirst--; return new HttpResponseMessage(HttpStatusCode.BadGateway); }
        string json = url switch
        {
            _ when url.Contains("methodology") => Methodology,
            _ when url.Contains("/24/query") => """{"features":[{"attributes":{"SENSITIVIT":"High","SENSFEAT":"within 20 km of known Cape Vulture restaurant sites"}},{"attributes":{"SENSITIVIT":"Low","SENSFEAT":"Low"}}]}""",
            _ when url.Contains("/40/query") => """{"error":{"code":500,"message":"Unable to complete operation."}}""",
            _ when url.Contains("EMF") && url.Contains("query") => """{"features":[{"attributes":{"Name":"Gauteng EMF","Document":"https://x/GPEMF.pdf"}},{"attributes":{"Name":"Dinokeng","Document":"https://x/Dinokeng.pdf"}}]}""",
            _ when url.Contains("Development_Zone") => """{"features":[{"attributes":{"Descriptio":"Emalahleni","Category":"REDZ"}}]}""",
            _ when url.Contains("returnCountOnly") => """{"count":43}""",
            _ => """{"features":[]}""",
        };
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}

public class DffeClientTests
{
    private static readonly GeoPolygon Site = GeoPolygon.FromRing((28.30, -25.60), (28.33, -25.60), (28.33, -25.57), (28.30, -25.57));

    private static (DffeClient, FakeDffe) Make(int failFirst = 0)
    {
        var fake = new FakeDffe { FailFirst = failFirst };
        var o = new DffeOptions { BaseUrl = "https://x", Retries = 2 };
        return (new DffeClient(new HttpClient(fake), o), fake);
    }

    [Fact]
    public async Task Screen_takes_the_highest_rating_per_theme_with_its_features()
    {
        var (dffe, _) = Make();
        var r = await dffe.ScreenAsync(Site);
        var avian = Assert.Single(r.Themes);
        Assert.Equal("Avian Theme", avian.Theme);
        Assert.Equal(Sensitivity.High, avian.Highest);
        Assert.Equal(["within 20 km of known Cape Vulture restaurant sites"], avian.Features);
        Assert.Equal(275, r.DataVersion);
        Assert.Contains("data version 275", r.Source);
    }

    [Fact]
    public async Task A_failing_theme_is_reported_and_the_rest_still_comes_back()
    {
        var (dffe, _) = Make();
        var r = await dffe.ScreenAsync(Site);
        Assert.Contains(r.Errors, e => e.StartsWith("Terrestrial Biodiversity Theme") && e.Contains("Unable to complete"));
        Assert.Equal(["Dinokeng", "Gauteng EMF"], r.Emfs.Select(e => e.Name));
        Assert.Equal(["Emalahleni (REDZ)"], r.DevelopmentZones);
    }

    [Fact]
    public async Task Only_combined_sensitivity_layers_are_queried_for_the_rating()
    {
        var (dffe, fake) = Make();
        await dffe.ScreenAsync(Site);
        Assert.DoesNotContain(fake.Calls, c => c.Contains("/13/query"));
        Assert.Contains(fake.Calls, c => c.Contains("/24/query") && c.Contains("esriGeometryPolygon") && c.Contains("4326"));
    }

    [Fact]
    public async Task A_bad_gateway_is_retried()
    {
        var (dffe, fake) = Make(failFirst: 1);
        Assert.Equal(275, await dffe.GetDataVersionAsync());
        Assert.Equal(2, fake.Calls.Count);
    }

    [Fact]
    public void Polygon_from_wkt_and_geojson_closes_rings_and_checks_the_area()
    {
        var w = GeoPolygon.FromWkt("POLYGON ((21.24 -28.46, 21.27 -28.46, 21.27 -28.43, 21.24 -28.46))");
        Assert.Equal(w.Rings[0][0], w.Rings[0][^1]);
        var g = GeoPolygon.FromGeoJson("""{"type":"Feature","geometry":{"type":"MultiPolygon","coordinates":[[[[28.3,-25.6],[28.33,-25.6],[28.33,-25.57]]],[[[28.4,-25.6],[28.43,-25.6],[28.43,-25.57]]]]}}""");
        Assert.Equal(2, g.Rings.Count);
        Assert.StartsWith("{\"rings\":[[[28.3,-25.6]", g.ToEsriJson());
        Assert.Throws<ArgumentException>(() => GeoPolygon.FromRing((-28.4, 21.2), (-28.4, 21.3), (-28.3, 21.3))); // lat/lon swapped
        Assert.Throws<ArgumentException>(() => GeoPolygon.FromWkt("POINT (21.2 -28.4)"));
    }

    [Fact]
    public async Task Backend_result_maps_to_the_dffe_result_with_emfs_and_differences()
    {
        var (dffe, _) = Make();
        var live = await dffe.ScreenAsync(Site);
        var spatial = new SpatialResult("done", "test", [new SpatialFinding { Layer = "Wetlands", Result = "buffer_hit" }]);
        var r = DffeInterpreter.FromBackend(live with { Errors = [] }, null, spatial);
        Assert.Equal("done", r.Status);
        Assert.Equal("High", r.Ratings["Avian Theme"]);
        Assert.Contains(r.Emfs!, e => e.StartsWith("Gauteng EMF | https://x/GPEMF.pdf"));
        Assert.StartsWith("DFFE Screening Tool layers", r.Source);
        Assert.Equal("partial", DffeInterpreter.FromBackend(live, null, null).Status);
    }
}

/// <summary>Against the real DFFE server. Runs only with DFFE_LIVE=1 so CI never depends on it.</summary>
public class DffeLiveTests
{
    [Fact]
    public async Task Gauteng_test_block_falls_in_the_gauteng_emf()
    {
        if (Environment.GetEnvironmentVariable("DFFE_LIVE") != "1") return;
        var dffe = new DffeClient(new HttpClient { Timeout = TimeSpan.FromMinutes(3) });
        var site = GeoPolygon.FromRing((28.30, -25.60), (28.33, -25.60), (28.33, -25.57), (28.30, -25.57));
        var r = await dffe.ScreenAsync(site);
        Assert.Empty(r.Errors);
        Assert.Equal(12, r.Themes.Count);
        Assert.Contains(r.Emfs, e => e.Name == "Gauteng EMF");
        Assert.Equal(Sensitivity.VeryHigh, r.Themes.Single(t => t.Theme == "Terrestrial Biodiversity Theme").Highest);
    }
}
