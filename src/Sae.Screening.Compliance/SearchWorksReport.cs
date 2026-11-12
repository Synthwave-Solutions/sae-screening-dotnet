using System.Text.RegularExpressions;
using Sae.Screening.Core;
using Sae.Screening.Core.Documents;
using Sae.Screening.Core.Llm;

namespace Sae.Screening.Compliance;

/// <summary>
/// The SearchWorks report is the KYC check (ADR-47). The model reads it into findings with their page; without a
/// model, a keyword scan flags the report for a person to read, so nothing is silently treated as clear.
/// </summary>
public static class SearchWorksReport
{
    private static readonly Dictionary<string, string[]> Keywords = new()
    {
        ["sanctions"] = ["sanction", "ofac", "sdn list", "un security council"],
        ["embargoes"] = ["embargo"],
        ["legal"] = ["litigation", "lawsuit", "judgment", "judgement", "liquidation", "business rescue", "fraud"],
        ["environmental"] = ["environmental offence", "pollution", "environmental authorisation"],
        ["social"] = ["labour dispute", "human rights", "community protest"],
        ["reliability"] = ["default", "adverse listing", "credit risk"],
    };

    public sealed class ReportFinding
    {
        public string EntityName { get; set; } = "";
        public string? Registration { get; set; }
        public string Category { get; set; } = "";
        public string Summary { get; set; } = "";
        public string PageOrSection { get; set; } = "";
    }

    public sealed class ReportFindings
    {
        public List<ReportFinding> Findings { get; set; } = [];
    }

    public static IReadOnlyList<string> Pages(byte[] content, string fileName) =>
        fileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)
            ? TextExtract.PdfPages(content)
            : [System.Text.Encoding.UTF8.GetString(content)];

    /// <summary>Without a model: any category term on a page flags the report for a person to read.</summary>
    public static IReadOnlyList<KycHit> KeywordScan(IReadOnlyList<string> pages, string entityName, string fileName,
                                                    string? registration = null)
    {
        var hits = new List<KycHit>();
        foreach (var (category, words) in Keywords)
        {
            for (var no = 1; no <= pages.Count; no++)
            {
                // per line: "Judgments: No record found." clears that line, not the whole page
                var lines = pages[no - 1].ToLowerInvariant().Split('\n').Where(l => !l.Contains("no record"));
                if (lines.Any(l => words.Any(w => Regex.IsMatch(l, @"\b" + Regex.Escape(w)))))
                {
                    hits.Add(new KycHit(entityName, category, $"{fileName} p.{no}", registration,
                        $"report mentions {category} terms, to be read by a person"));
                    break;
                }
            }
        }
        return hits;
    }

    public static async Task<IReadOnlyList<KycHit>> ReadAsync(byte[] content, string fileName, IReadOnlyList<Entity> entities,
                                                              ILlm? llm = null, CancellationToken ct = default)
    {
        var pages = Pages(content, fileName);
        if (llm is not { IsConfigured: true })
            return entities.SelectMany(e => KeywordScan(pages, e.Name, fileName, e.Registration)).ToList();
        var report = string.Join("\n\n", pages.Select((t, i) => $"[page {i + 1}]\n{t}"));
        if (report.Length > 180_000) report = report[..180_000];
        var prompt = Resources.Fill(Resources.Text("compliance", "prompts", "kyc_report.md"), new Dictionary<string, string>
        {
            ["entities"] = string.Join("\n", entities.Select(e => $"- {e.Name} ({e.Role}), registration {e.Registration ?? "unknown"}")),
            ["filename"] = fileName,
            ["report"] = report,
        });
        var parsed = await llm.ParseAsync<ReportFindings>(ComplianceAgent.SystemPrompt(), prompt, ct);
        return parsed.Findings.Select(f => new KycHit(f.EntityName, f.Category.ToLowerInvariant(),
            $"{fileName} {f.PageOrSection}".Trim(), f.Registration, f.Summary)).ToList();
    }
}
