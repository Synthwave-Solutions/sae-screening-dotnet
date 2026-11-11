using Sae.Screening.Core;
using Sae.Screening.Core.Documents;
using Sae.Screening.Core.Domain;

namespace Sae.Screening.Spatial;

/// <summary>Appendix B of the screening report: trigger lists for environmental approvals (resources/spatial/triggers.yaml).</summary>
public sealed class TriggerList
{
    public string Version { get; set; } = "";
    public List<TriggerEntry> Triggers { get; set; } = [];
    public static TriggerList Load() => Resources.Yaml<TriggerList>("spatial", "triggers.yaml") ?? new TriggerList();
}

public sealed class TriggerEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Requirement { get; set; }
    public string? Legislation { get; set; }
}

/// <summary>
/// The spatial findings document in 02 Spatial: a checklist of yes or no per layer with the attribute and the risk,
/// the focus for an on-site investigation, and what the hits trigger in Appendix B. It prepares, it does not decide.
/// </summary>
public static class SpatialDocument
{
    public const string FileName = "Spatial findings.docx";
    public const string Folder = "02 Spatial";

    public static byte[] Build(SpatialResult result, IReadOnlyDictionary<string, string> fields)
    {
        string F(string k) => fields.TryGetValue(k, out var v) ? v : "";
        var triggers = TriggerList.Load().Triggers.ToDictionary(t => t.Id);
        var d = new DocxBuilder()
            .Title($"Spatial findings: {F("site_name")} ({F("site_id")})")
            .Paragraph($"Prepared by the Spatial Analysis agent. Layer catalogue version {result.CatalogueVersion}. " +
                       $"Screening type {F("screening_type")}. Desktop level: every hit is to be verified.");
        if (result.Status != "done")
            d.Paragraph($"The spatial model did not run: {(string.IsNullOrEmpty(result.Note) ? result.Status : result.Note)}.");

        d.Heading("1. Checklist per layer").Table(
            ["Layer", "Hit", "Distance (m)", "Buffer (m)", "Attribute", "Risk", "Source, date"],
            result.Findings.Select(f => (IReadOnlyList<string?>)[
                f.Layer,
                f.Result switch { "site_hit" => "yes, on site", "buffer_hit" => "yes, in buffer", "no_hit" => "no", _ => f.Result },
                f.DistanceM?.ToString("0.0"), f.BufferM?.ToString("0"),
                string.Join("; ", f.Attributes.Select(a => string.Join(", ", a.Select(kv => $"{kv.Key}: {kv.Value}")))),
                f.Risk, $"{f.Source} {f.SourceDate}".Trim()]));

        d.Heading("2. Focus for an on-site investigation");
        var high = result.Findings.Where(f => f.OnSiteCheck).ToList();
        if (high.Count == 0) d.Paragraph("No high-risk item by the attribute rules.");
        foreach (var f in high)
            d.Bullet($"{f.Layer}: {f.Meaning ?? "high risk by attribute"}. Verify on site before proceeding; a fatal flaw assessment may be needed.");

        d.Heading("3. Appendix B: what this triggers");
        var ids = result.Findings.Where(f => f.Result is "site_hit" or "buffer_hit").SelectMany(f => f.Triggers).Distinct().Order().ToList();
        if (ids.Count == 0) d.Paragraph("No trigger set. Trigger mapping per layer comes from Gabby's table [confirm].");
        else
            d.Table(["Trigger", "Requirement", "Legislation"], ids.Select(i => (IReadOnlyList<string?>)[
                triggers.TryGetValue(i, out var t) ? t.Name : i, triggers.GetValueOrDefault(i)?.Requirement ?? "[confirm]",
                triggers.GetValueOrDefault(i)?.Legislation ?? ""]));

        d.Heading("4. For the environmental rep");
        var human = result.Findings.Where(f => f.NeedsHuman).ToList();
        if (human.Count == 0) d.Paragraph("Nothing needs a human call.");
        foreach (var f in human) d.Bullet($"{f.Layer}: {(string.IsNullOrEmpty(f.Reason) ? f.Result : f.Reason)}");
        return d.ToBytes();
    }
}
