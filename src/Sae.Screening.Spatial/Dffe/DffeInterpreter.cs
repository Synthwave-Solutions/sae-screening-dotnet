using System.Globalization;
using System.Text.RegularExpressions;
using Sae.Screening.Core;
using Sae.Screening.Core.Domain;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Sae.Screening.Spatial;

public sealed class ThemeMap
{
    public string Version { get; set; } = "";
    public Dictionary<string, List<string>> Themes { get; set; } = new();
    public static ThemeMap Load() => Resources.Yaml<ThemeMap>("dffe", "theme_map.yaml");
}

/// <summary>
/// DFFE Interpreter (ground mount only): reads the DFFE screening report PDF in 03 DFFE, the sensitivity per theme
/// and the specialist assessments it asks for, and notes where our GIS buffers flag something DFFE rates Low.
/// The patterns are a first draft to tune against the real report (session 4).
/// </summary>
public static partial class DffeInterpreter
{
    public const string Folder = "03 DFFE";
    public const string Source = "DFFE screening report (03 DFFE)";
    private static readonly string[] Order = ["low", "medium", "high", "very high"];

    [GeneratedRegex(@"(?<theme>[A-Z][A-Za-z ]+? Theme)\s*[:|\-]?\s*(?:sensitivity\s*)?(?<rating>Very High|High|Medium|Low)", RegexOptions.IgnoreCase)]
    private static partial Regex ThemeLine();

    [GeneratedRegex(@"^\s*\d+\s+(?<name>[A-Z][A-Za-z ,&\-]+(?:Assessment|Impact Assessment|Statement|Study))\s*$", RegexOptions.Multiline)]
    private static partial Regex AssessmentLine();

    public static DffeResult Run(byte[]? pdf, SpatialResult? spatial)
    {
        if (pdf is null)
            return new DffeResult("no_report", new Dictionary<string, string>(), [], [], "DFFE screening report not yet in the folder (03 DFFE)");
        var (ratings, assessments) = Parse(ExtractText(pdf));
        var diffs = spatial is { Status: "done" } ? Differences(ratings, spatial.Findings, LayerCatalogue.Load()) : [];
        return new DffeResult("done", ratings, assessments, diffs, Source);
    }

    /// <summary>
    /// From the DFFE backend (session 4, DF-D05): the per-theme ratings come straight from the DFFE layers, the EMFs
    /// from the EMF layer. The specialist assessments still come from the PDF report when it is in 03 DFFE.
    /// </summary>
    public static DffeResult FromBackend(Sae.Screening.Dffe.DffeScreening live, byte[]? pdf, SpatialResult? spatial)
    {
        var ratings = live.Themes.ToDictionary(t => t.Theme, t => t.Rating);
        var features = live.Themes.ToDictionary(t => t.Theme, t => (IReadOnlyList<string>)t.Features);
        var assessments = pdf is null ? [] : Parse(ExtractText(pdf)).Assessments;
        var diffs = spatial is { Status: "done" } ? Differences(ratings, spatial.Findings, LayerCatalogue.Load()) : [];
        var status = live.Themes.Count == 0 ? "error" : live.Errors.Count > 0 ? "partial" : "done";
        return new DffeResult(status, ratings, assessments, diffs, live.Source,
            live.Emfs.Select(e => $"{e.Name} | {e.DocumentUrl}").ToList(), features);
    }

    public static string ExtractText(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        return string.Join("\n", doc.GetPages().Select(p => ContentOrderTextExtractor.GetText(p)));
    }

    public static (Dictionary<string, string> Ratings, List<string> Assessments) Parse(string text)
    {
        text = text.Replace("\r\n", "\n");
        var ti = CultureInfo.InvariantCulture.TextInfo;
        var ratings = new Dictionary<string, string>();
        foreach (Match m in ThemeLine().Matches(text))
        {
            var theme = string.Join(' ', m.Groups["theme"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => ti.ToTitleCase(w.ToLowerInvariant())));
            var rating = ti.ToTitleCase(m.Groups["rating"].Value.ToLowerInvariant());
            if (!ratings.TryGetValue(theme, out var prev) || Array.IndexOf(Order, rating.ToLowerInvariant()) > Array.IndexOf(Order, prev.ToLowerInvariant()))
                ratings[theme] = rating;
        }
        var assessments = AssessmentLine().Matches(text).Select(m => m.Groups["name"].Value.Trim()).Distinct().Order().ToList();
        return (ratings, assessments);
    }

    /// <summary>Layers our GIS flags (site or buffer hit) whose DFFE theme is rated Low: noted for Gabby.</summary>
    public static List<DffeDifference> Differences(IReadOnlyDictionary<string, string> ratings, IEnumerable<SpatialFinding> findings,
                                                   LayerCatalogue catalogue)
    {
        var names = catalogue.Layers.ToDictionary(e => e.Id, e => e.Name);
        var hits = findings.Where(f => f.Result is "site_hit" or "buffer_hit").Select(f => f.Layer).ToHashSet();
        var outp = new List<DffeDifference>();
        foreach (var (theme, ids) in ThemeMap.Load().Themes)
        {
            var flagged = ids.Where(i => names.TryGetValue(i, out var n) && hits.Contains(n)).Select(i => names[i]).ToList();
            if (ratings.TryGetValue(theme, out var r) && r == "Low" && flagged.Count > 0)
                outp.Add(new DffeDifference(theme, r, flagged));
        }
        return outp;
    }
}
