using Sae.Screening.Core;
using Sae.Screening.Core.Config;
using Sae.Screening.Core.Domain;
using Sae.Screening.Core.Llm;
using Sae.Screening.Core.Ports;

namespace Sae.Screening.Compliance;

public sealed record ComplianceCheck(ComplianceRun Run, ComplianceSummary Summary, string DocUrl);

/// <summary>
/// Wires the agent to the outside world: SharePoint (Annexure A, the SearchWorks report, the check document),
/// SearchWorks, the web tools and the model. Used by the Coordinator and by the monitoring job, so both run the
/// exact same check.
/// </summary>
public sealed class ComplianceService(Connectors connectors, ScreeningOptions options, ILlm llm)
{
    private const string ToolsHint =
        "\n\nTools: web_search and web_extract for the web; sharepoint_search and sharepoint_read for Solar Africa's own " +
        "documents (Annexure A, supplementary exclusion criteria such as the IFC list, method notes); " +
        "searchworks_company_lookup to confirm a registration number.";

    /// <summary>Optional override for tests: the SearchWorks evidence provider.</summary>
    public IKycProvider? KycOverride { get; init; }

    /// <param name="fileName">The document name; monitoring writes a dated copy so the screening's record stays intact.</param>
    /// <param name="freshSearchWorks">Call SearchWorks again instead of reusing the report in the folder (monitoring).</param>
    public async Task<ComplianceCheck> RunAsync(IReadOnlyDictionary<string, string> fields, string folderPath, CancellationToken ct = default,
                                                string? fileName = null, bool freshSearchWorks = false)
    {
        var rules = ComplianceRules.Load();
        var entities = ComplianceAgent.EntitiesFromFields(fields);
        var folder = $"{folderPath}/{ComplianceDocument.Folder}";
        var model = llm.IsConfigured ? llm : null;
        var kyc = KycOverride ?? new ReportKyc(connectors, folder, entities, model) { Fresh = freshSearchWorks };

        var research = Research(rules);
        if (entities.Any(e => e.PrivateIndividual)) research = null; // POPIA: no online research on a private individual

        var annexure = await LoadAnnexureAsync(rules, ct);
        var project = ComplianceAgent.ProjectFromFields(fields);
        OnlineResearch? online = null;
        if (research is not null)
        {
            if (rules.Kyc.OnlineResearch.ClarifyExclusions)
                project.ResearchedActivities = await ResearchActivitiesAsync(research, entities[0], annexure, rules, project, ct);
            online = new OnlineResearch(research, rules) { Context = project.Description };
        }

        var run = await ComplianceAgent.RunAsync(entities, kyc, rules, project, annexure, online, fields, model, ct);
        var url = await connectors.SharePoint.UploadAsync(folder, fileName ?? ComplianceDocument.FileName, ComplianceDocument.Build(run, fields), ct);
        return new ComplianceCheck(run, ComplianceAgent.PublicSummary(run, url), url);
    }

    private ResearchFn? Research(ComplianceRules rules)
    {
        if (!llm.IsConfigured || !options.WebResearchEnabled || !rules.Kyc.OnlineResearch.Enabled) return null;
        if (!string.Equals(options.ResearchBackend, "tavily", StringComparison.OrdinalIgnoreCase)) return null;
        var tools = ResearchTools.Create(connectors);
        return async (prompt, _, ct) =>
        {
            var run = await llm.RunToolsAsync(ComplianceAgent.SystemPrompt(), prompt + ToolsHint, tools, ct);
            return (run.Text, ResearchTools.Sources(run.Calls));
        };
    }

    /// <summary>Session 3: "we do a Google search on their company" to see whether an exclusion criterion applies.</summary>
    private static async Task<string> ResearchActivitiesAsync(ResearchFn research, Entity entity, Annexure annexure,
                                                              ComplianceRules rules, Project project, CancellationToken ct)
    {
        var prompt = Resources.Fill(Resources.Text("compliance", "prompts", "activities.md"), new Dictionary<string, string>
        {
            ["entity"] = entity.Name,
            ["registration"] = entity.Registration ?? "unknown",
            ["context"] = project.Description.Length > 0 ? project.Description : "a solar energy project",
            ["criteria"] = string.Join("\n", annexure.Criteria.Select(c => $"{c.Id}. {c.Text}")),
        });
        var (text, sources) = await research(prompt, rules.Kyc.OnlineResearch.MaxSearches, ct);
        return sources.Count == 0 ? text : text + "\nSources: " + string.Join(", ", sources.Take(10).Select(s => s.Url));
    }

    private async Task<Annexure> LoadAnnexureAsync(ComplianceRules rules, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(options.AnnexureAPath))
        {
            var path = options.AnnexureAPath.Trim('/');
            var cut = path.LastIndexOf('/');
            var (folder, name) = cut < 0 ? ("", path) : (path[..cut], path[(cut + 1)..]);
            try { return AnnexureLoader.Load(await connectors.SharePoint.ReadAsync(folder, name, ct), name); }
            catch (Exception) { /* unreadable or moved: the fallback says so in the document */ }
        }
        return AnnexureLoader.Fallback(rules);
    }
}

/// <summary>
/// SearchWorks evidence for every entity, read once per check (ADR-47). Order: SearchWorks files the rep dropped in
/// 04 Compliance; otherwise the SearchWorks API (KYC report and compliance screening), saved into the folder so the
/// evidence stays with the screening.
/// </summary>
public sealed class ReportKyc(Connectors c, string folder, IReadOnlyList<Entity> entities, ILlm? llm) : IKycProvider
{
    private static readonly string[] Readable = [".pdf", ".json", ".txt"];
    private IReadOnlyList<KycHit>? _hits;
    public IReadOnlyList<string> Sources { get; private set; } = [];
    /// <summary>Skip the reports already in the folder and ask SearchWorks again (monitoring).</summary>
    public bool Fresh { get; init; }

    private async Task<IReadOnlyList<KycHit>> LoadAsync(CancellationToken ct)
    {
        var names = (await c.SharePoint.ListAsync(folder, ct))
            .Where(n => n != ComplianceDocument.FileName && Readable.Any(x => n.EndsWith(x, StringComparison.OrdinalIgnoreCase))).ToList();
        var chosen = names.Where(n => n.Contains("searchworks", StringComparison.OrdinalIgnoreCase)).ToList();
        if (chosen.Count == 0) chosen = names.Where(n => n.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)).ToList();
        var reports = new List<(string Name, byte[] Content)>();
        if (!Fresh)
            foreach (var n in chosen) reports.Add((n, await c.SharePoint.ReadAsync(folder, n, ct)));
        if (reports.Count == 0)
            foreach (var e in entities)
                foreach (var search in new[] { "company_report", "compliance_screening" })
                {
                    var got = await c.SearchWorks.CallAsync(search, e.Name, e.Registration, ct);
                    if (got is null) continue;
                    await c.SharePoint.UploadAsync(folder, got.Name, got.Content, ct);
                    reports.Add((got.Name, got.Content));
                }
        Sources = reports.Select(r => r.Name).ToList();
        var hits = new List<KycHit>();
        foreach (var (name, content) in reports) hits.AddRange(await SearchWorksReport.ReadAsync(content, name, entities, llm, ct));
        return hits;
    }

    /// <summary>
    /// Hits for one entity. Names are compared without legal suffixes and punctuation ("EXAMPLE AGRI PTY LTD" is
    /// "Example Agri (Pty) Ltd"). A hit that matches no entity (for example a director) is never dropped: it goes to
    /// the client, so a sanctions or embargo hit always reaches a person.
    /// </summary>
    public async Task<IReadOnlyList<KycHit>> CheckAsync(Entity entity, CancellationToken ct = default)
    {
        _hits ??= await LoadAsync(ct);
        var key = NormName(entity.Name);
        bool Mine(KycHit h, string k) { var n = NormName(h.EntityName); return n.Length == 0 || n == k || n.Contains(k) || (n.Length > 0 && k.Contains(n)); }
        var mine = _hits.Where(h => Mine(h, key)).ToList();
        if (entity.Role == "client")
            mine.AddRange(_hits.Where(h => !entities.Any(e => Mine(h, NormName(e.Name))))
                .Select(h => h with { Summary = $"{h.Summary} (named in the report: {h.EntityName}; not matched to the client by name)".Trim() }));
        return mine;
    }

    public static string NormName(string? name)
    {
        var s = System.Text.RegularExpressions.Regex.Replace((name ?? "").ToLowerInvariant(), @"[^a-z0-9 ]", " ");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\b(pty|ltd|limited|proprietary|inc|incorporated|cc|npc|soc|holdings)\b", " ");
        return System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
    }
}
