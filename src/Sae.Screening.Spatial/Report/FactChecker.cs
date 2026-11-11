using Sae.Screening.Core.Domain;

namespace Sae.Screening.Spatial;

/// <summary>Fact-Checker: every finding carries a source before anything reaches the report (ADR-09).</summary>
public static class FactChecker
{
    public static FactCheckResult Run(ScreeningState state)
    {
        var unsupported = new List<string>();
        if (state.Compliance is { } c && string.IsNullOrWhiteSpace(c.DocUrl))
            unsupported.Add("compliance: the check document is missing");
        foreach (var f in state.Spatial?.Findings ?? [])
            if (f.Result is "site_hit" or "buffer_hit" or "no_hit" && (string.IsNullOrWhiteSpace(f.Source) || string.IsNullOrWhiteSpace(f.SourceDate)))
                unsupported.Add($"spatial: {f.Layer} has no source or source date");
        if (state.Dffe is { Status: "done" } d && string.IsNullOrWhiteSpace(d.Source))
            unsupported.Add("dffe: the report source is missing");
        return new FactCheckResult(unsupported.Count == 0 ? "pass" : "fail", unsupported);
    }
}
