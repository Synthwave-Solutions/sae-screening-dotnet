using Sae.Screening.Core.Documents;
using Sae.Screening.Core.Domain;

namespace Sae.Screening.Spatial;

public sealed record ReportOutput(string Outcome, IReadOnlyList<string> Reasons, string Summary, byte[] Docx);

/// <summary>
/// Report Composer: the screening report with a consolidation section and a proposed outcome. The agent prepares,
/// the team decides: the outcome is go or conditional, never no-go. Compliance links the separate check document and
/// copies no KYC details (ADR-32, ADR-41). Section order follows a draft until Gabby shares the locked template.
/// </summary>
public static class ReportComposer
{
    public const string FileName = "Screening report (draft).docx";
    public const string Folder = "05 Report";

    public static readonly string[] Sections =
    [
        "Summary and proposed outcome", "Project", "Compliance and KYC", "Spatial screening", "DFFE screening",
        "Consolidation: what was triggered", "For the environmental rep", "Sources and versions",
    ];

    public static (string Outcome, List<string> Reasons) ProposeOutcome(ScreeningState s)
    {
        var reasons = new List<string>();
        var sp = s.Spatial;
        foreach (var f in sp?.Findings ?? [])
            if (f.NeedsHuman) reasons.Add($"Spatial: {f.Layer} ({f.Result.Replace('_', ' ')}, {f.Reason})" + (f.OnSiteCheck ? ", on-site check" : ""));
        foreach (var d in s.Dffe?.Differences ?? [])
            reasons.Add($"DFFE versus GIS: {d.Theme} rated {d.DffeRating}, GIS flags {string.Join(", ", d.GisLayers)}");
        if (s.FactCheck is { Status: "fail" }) reasons.Add("Fact-check: findings without a source");
        if (s.Exco?.Decision == "exception") reasons.Add("Compliance: continued on an EXCO exception");
        if (sp is null || sp.Status == "stub") reasons.Add("Spatial: the model has not run yet (catalogue or layers not confirmed)");
        return (reasons.Count > 0 ? "conditional" : "go", reasons);
    }

    public static ReportOutput Compose(ScreeningState s)
    {
        var (outcome, reasons) = ProposeOutcome(s);
        var d = new DocxBuilder()
            .Title($"Environmental screening: {s.Field("site_name")} ({s.Field("site_id")})")
            .Paragraph("DRAFT prepared by the screening agent. Proposed outcome for the environmental rep to decide.");

        d.Heading(Sections[0]).Paragraph($"Proposed outcome: {outcome.ToUpperInvariant()}");
        foreach (var r in reasons) d.Bullet(r);

        d.Heading(Sections[1]).Table(["Field", "Value"], s.Fields.Select(kv => (IReadOnlyList<string?>)[kv.Key, kv.Value]));

        d.Heading(Sections[2]);
        var c = s.Compliance;
        d.Paragraph($"Result: {c?.Status ?? "not run"}. Lists: {string.Join(", ", (c?.ListVersions ?? new Dictionary<string, string>()).Select(kv => $"{kv.Key} {kv.Value}"))}.");
        if (!string.IsNullOrEmpty(c?.Issue)) d.Paragraph($"Issue raised to EXCO: {c.Issue}");
        if (s.Exco is { } x)
            d.Paragraph($"EXCO decision: {x.Decision.Replace('_', ' ')}, by {x.By} on {x.At}. Grounds: {(string.IsNullOrWhiteSpace(x.Grounds) ? "none given" : x.Grounds)}.");
        d.Paragraph($"Full findings: Compliance and KYC check (annex), {c?.DocUrl ?? "not available"}.");

        d.Heading(Sections[3]);
        var sp = s.Spatial;
        d.Paragraph($"Catalogue version {sp?.CatalogueVersion}. Status: {sp?.Status ?? "not run"}." + (sp?.DocUrl is { } u ? $" Findings document: {u}." : ""));
        if (sp is { Findings.Count: > 0 })
            d.Table(["Layer", "Result", "Buffer (m)", "Distance (m)", "Risk", "Source, date", "Rule"],
                sp.Findings.Select(f => (IReadOnlyList<string?>)[f.Layer, f.Result, f.BufferM?.ToString("0"), f.DistanceM?.ToString("0.0"),
                    f.Risk, $"{f.Source} {f.SourceDate}".Trim(), f.Reason]));

        d.Heading(Sections[4]);
        var df = s.Dffe;
        if (s.Field("screening_type") == "rooftop") d.Paragraph("Not triggered: rooftop screening.");
        else if (df is null) d.Paragraph("Not run.");
        else
        {
            d.Paragraph($"Status: {df.Status}." + (df.Source.Length > 0 ? $" Source: {df.Source}." : ""));
            if (df.Ratings.Count > 0 && df.Features is { } feats)
                d.Table(["Theme", "DFFE sensitivity", "Why (DFFE features)"], df.Ratings.Select(kv => (IReadOnlyList<string?>)[kv.Key, kv.Value,
                    string.Join("; ", feats.TryGetValue(kv.Key, out var f) ? f.Take(5) : [])]));
            else if (df.Ratings.Count > 0)
                d.Table(["Theme", "DFFE sensitivity"], df.Ratings.Select(kv => (IReadOnlyList<string?>)[kv.Key, kv.Value]));
            foreach (var a in df.SpecialistAssessments) d.Bullet(a);
            if (df.Emfs is { Count: > 0 } emfs)
            {
                d.Paragraph("Environmental Management Frameworks the site falls in (check the zoning in each EMF):");
                foreach (var e in emfs) d.Bullet(e);
            }
        }

        d.Heading(Sections[5]);
        var triggered = (sp?.Findings ?? []).Where(f => f.Result is "site_hit" or "buffer_hit").Select(f => f.Layer).ToList();
        var dffeText = s.Field("screening_type") == "rooftop" || df is null ? "not triggered"
            : df.Ratings.Count > 0 ? string.Join(", ", df.Ratings.Select(kv => $"{kv.Key} {kv.Value}")) : df.Status;
        d.Paragraph($"Compliance: {c?.Status ?? "not run"}. Spatial layers triggered: {(triggered.Count > 0 ? string.Join(", ", triggered) : "none")}. DFFE: {dffeText}.");

        d.Heading(Sections[6]);
        foreach (var r in reasons.Count > 0 ? reasons : ["Nothing needs a human call."]) d.Bullet(r);

        d.Heading(Sections[7]).Paragraph(
            $"Compliance rules {c?.RulesVersion}; catalogue {sp?.CatalogueVersion}; fact-check {s.FactCheck?.Status ?? "not run"}.");

        var summary = $"Proposed outcome: {outcome.ToUpperInvariant()}." + (reasons.Count > 0 ? $" {reasons.Count} point(s) for the environmental rep." : "");
        return new ReportOutput(outcome, reasons, summary, d.ToBytes());
    }
}
