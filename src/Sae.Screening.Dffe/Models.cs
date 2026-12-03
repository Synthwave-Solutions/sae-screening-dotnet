using System.Text.Json.Serialization;

namespace Sae.Screening.Dffe;

/// <summary>Where the DFFE services live. The defaults are the public production endpoints.</summary>
public sealed class DffeOptions
{
    public string BaseUrl { get; set; } = "https://screening.environment.gov.za";
    /// <summary>How many layer queries run at once. Keep it low: this is a public government service.</summary>
    public int MaxParallel { get; set; } = 4;
    /// <summary>Retries per call on a network error or a 5xx answer.</summary>
    public int Retries { get; set; } = 3;
    /// <summary>Page size for a full layer export (the server maximum is 2000).</summary>
    public int PageSize { get; set; } = 2000;
    /// <summary>How long to wait for a layer extract (geoprocessing job) before giving up.</summary>
    public TimeSpan ExtractTimeout { get; set; } = TimeSpan.FromMinutes(10);

    public string ConfigUrl => $"{BaseUrl}/ScreenToolConfigService/api/methodology/";
    public string MapsUrl => $"{BaseUrl}/server/rest/services/ScreeningMaps";
    public string EmfLayerUrl => $"{MapsUrl}/EMF/MapServer/0";
    public string DevelopmentZoneLayerUrl => $"{MapsUrl}/Development_Zone/MapServer/0";
    public string ExtractTaskUrl => $"{BaseUrl}/server/rest/services/ScreeningGP/ExtractMethodologyLayers/GPServer/Extract%20Methodology%20Layers";
}

/// <summary>The sensitivity order DFFE uses. "None" means no feature of the theme touches the site.</summary>
public enum Sensitivity { None = 0, Low = 1, Medium = 2, High = 3, VeryHigh = 4 }

public static class SensitivityText
{
    public static Sensitivity Parse(string? s) => (s ?? "").Trim().ToLowerInvariant() switch
    {
        "very high" => Sensitivity.VeryHigh,
        "high" => Sensitivity.High,
        "medium" => Sensitivity.Medium,
        "low" => Sensitivity.Low,
        _ => Sensitivity.None,
    };

    public static string ToText(this Sensitivity s) => s switch
    {
        Sensitivity.VeryHigh => "Very High",
        Sensitivity.None => "None",
        _ => s.ToString(),
    };
}

/// <summary>One methodology from the DFFE configuration service (Solar PV, Wind, General and the activity types).</summary>
public sealed class Methodology
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string RelativeMapServiceUrl { get; set; } = "";
    public string AbsoluteMapServiceUrl { get; set; } = "";
    public List<MethodologyLayer> Layers { get; set; } = [];

    /// <summary>The highest layer version in this methodology: it goes up when DFFE republishes its data.</summary>
    [JsonIgnore] public int Version => Layers.Count == 0 ? 0 : Layers.Max(l => l.VersionNumber);

    /// <summary>One "Combined Sensitivity" layer per theme: the layer the PDF report's theme rating comes from.</summary>
    [JsonIgnore]
    public IEnumerable<MethodologyLayer> CombinedLayers =>
        Layers.Where(l => l.Name.EndsWith("Combined Sensitivity", StringComparison.OrdinalIgnoreCase));
}

public sealed class MethodologyLayer
{
    public int Id { get; set; }
    public int AgsLayerId { get; set; }
    public string Name { get; set; } = "";
    public bool UseInReport { get; set; }
    public bool CanDownload { get; set; }
    public int VersionNumber { get; set; }
    public string ThemeName { get; set; } = "";
}

internal sealed class MethodologyList
{
    public List<Methodology> MethodologyObjects { get; set; } = [];
}

/// <summary>The rating for one theme on one site, with the features that cause it.</summary>
public sealed record ThemeSensitivity(string Theme, Sensitivity Highest, IReadOnlyList<string> Features, string LayerUrl)
{
    public string Rating => Highest.ToText();
}

/// <summary>An Environmental Management Framework the site falls in, with the link to its document.</summary>
public sealed record EmfHit(string Name, string DocumentUrl);

/// <summary>The result of screening one site against the DFFE layers: what the PDF report's summary table shows.</summary>
public sealed record DffeScreening(
    string Methodology,
    int DataVersion,
    DateTimeOffset QueriedAt,
    IReadOnlyList<ThemeSensitivity> Themes,
    IReadOnlyList<EmfHit> Emfs,
    IReadOnlyList<string> DevelopmentZones,
    IReadOnlyList<string> Errors)
{
    /// <summary>The source line for the findings document and the Fact-Checker.</summary>
    public string Source => $"DFFE Screening Tool layers ({Methodology}, data version {DataVersion}, queried {QueriedAt:yyyy-MM-dd HH:mm} UTC)";

    public IEnumerable<ThemeSensitivity> HighOrVeryHigh => Themes.Where(t => t.Highest >= Sensitivity.High);
}
