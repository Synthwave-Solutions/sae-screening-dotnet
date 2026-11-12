using System.Text.Json;
using Sae.Screening.Core;

namespace Sae.Screening.Compliance;

public sealed record ResearchSource(string Url, string Title);

/// <summary>(prompt, max searches) -> (final text, the sources the agent used).</summary>
public delegate Task<(string Text, IReadOnlyList<ResearchSource> Sources)> ResearchFn(string prompt, int maxSearches, CancellationToken ct);

/// <summary>
/// Supplementary online research for KYC (ADR-47): every finding keeps its URL and date. A finding the model rates
/// low confidence, or with a URL the agent never visited, is marked unconfirmed (possibly another company).
/// </summary>
public sealed class OnlineResearch(ResearchFn research, ComplianceRules rules) : IKycProvider
{
    public string Context { get; set; } = "";

    public async Task<IReadOnlyList<KycHit>> CheckAsync(Entity entity, CancellationToken ct = default)
    {
        var cfg = rules.Kyc.OnlineResearch;
        var hint = (cfg.TrustedSources.Count > 0 ? $"Prefer these sources: {string.Join(", ", cfg.TrustedSources)}. " : "")
                 + (cfg.IgnoreSources.Count > 0 ? $"Ignore these sources: {string.Join(", ", cfg.IgnoreSources)}." : "");
        var prompt = Resources.Fill(Resources.Text("compliance", "prompts", "research.md"), new Dictionary<string, string>
        {
            ["entity"] = entity.Name,
            ["registration"] = entity.Registration ?? "unknown",
            ["role"] = entity.Role,
            ["context"] = string.IsNullOrWhiteSpace(Context) ? "a solar energy project" : Context,
            ["sources_hint"] = hint,
        });
        var (text, sources) = await research(prompt, cfg.MaxSearches, ct);
        var visited = sources.Select(s => s.Url).ToHashSet();
        var categories = rules.Kyc.Categories.ToHashSet();
        var hits = new List<KycHit>();
        foreach (var f in LastJsonFindings(text))
        {
            var category = (Str(f, "category")).ToLowerInvariant();
            var url = Str(f, "source_url");
            if (!categories.Contains(category) || url.Length == 0) continue; // no source, no finding
            var summary = Str(f, "summary");
            if (Str(f, "confidence") == "low" || (visited.Count > 0 && !visited.Contains(url))) summary = "[unconfirmed] " + summary;
            hits.Add(new KycHit(entity.Name, category, url, null, summary, Str(f, "source_date")));
        }
        return hits;
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    /// <summary>The findings array of the last JSON object in the answer.</summary>
    public static IReadOnlyList<JsonElement> LastJsonFindings(string text)
    {
        var end = text.LastIndexOf('}');
        if (end < 0) return [];
        for (var start = text.LastIndexOf('{', end); start >= 0; start = start > 0 ? text.LastIndexOf('{', start - 1) : -1)
        {
            try
            {
                using var doc = JsonDocument.Parse(text[start..(end + 1)]);
                if (doc.RootElement.TryGetProperty("findings", out var arr) && arr.ValueKind == JsonValueKind.Array)
                    return arr.EnumerateArray().Select(x => x.Clone()).ToList();
            }
            catch (JsonException) { }
            if (start == 0) break;
        }
        return [];
    }
}
