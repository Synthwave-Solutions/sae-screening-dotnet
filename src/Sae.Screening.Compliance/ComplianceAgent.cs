using System.Text.RegularExpressions;
using Sae.Screening.Core;
using Sae.Screening.Core.Domain;
using Sae.Screening.Core.Llm;

namespace Sae.Screening.Compliance;

/// <summary>
/// Compliance & KYC agent (working session 3). Two separate checks (ADR-26): the exclusion check against Annexure A,
/// and the KYC check on the client and its parent. Deterministic rules decide CLEAR or FLAG, so every verdict is
/// explainable; the model reads documents, researches and writes the reasons behind those rules. Without a model
/// the agent still runs on keywords and templated reasons, which is how the tests and the local demo run.
/// </summary>
public static class ComplianceAgent
{
    public static string SystemPrompt() => Resources.Text("compliance", "instructions.md");

    public static bool Yes(string? v) => (v ?? "").Trim().ToLowerInvariant() is "yes" or "true" or "y" or "1";

    private static bool Matches(string text, string term) =>
        Regex.IsMatch(text.ToLowerInvariant(), @"\b" + Regex.Escape(term.ToLowerInvariant()) + @"\b");

    public static string ContractKey(string? value, ComplianceRules rules)
    {
        var v = (value ?? "").Trim().ToLowerInvariant();
        foreach (var key in new[] { "ppa", "outright_purchase" })
            if (rules.ContractType.Rule(key).Labels.Any(l => v == l.ToLowerInvariant() || (v.Length > 0 && v.Contains(l.ToLowerInvariant()))))
                return key;
        return "unknown";
    }

    // ---- check 1: exclusions -------------------------------------------------------------------------
    public sealed class ExclusionHit
    {
        public string CriterionId { get; set; } = "";
        public bool Applies { get; set; }
        public string Reason { get; set; } = "";
        public string Evidence { get; set; } = "";
        public string ToConfirm { get; set; } = "";
    }

    public sealed class ExclusionAssessment
    {
        public List<ExclusionHit> Hits { get; set; } = [];
    }

    public static async Task<List<Finding>> ExclusionCheckAsync(IReadOnlyList<Entity> entities, ComplianceRules rules,
        Annexure? annexure = null, Project? project = null, ILlm? llm = null, CancellationToken ct = default)
    {
        annexure ??= AnnexureLoader.Fallback(rules);
        var source = $"{annexure.Name} (version {annexure.Version})";
        var projectText = project?.AsText() ?? "";
        var findings = new List<Finding>();
        var seen = new HashSet<(string, string)>();

        var requestText = project?.AsText(includeResearch: false) ?? "";
        foreach (var crit in annexure.Criteria) // deterministic: keywords the list owner wrote into the criterion
            foreach (var entity in entities.Where(e => rules.ApplyTo.Contains(e.Role)))
            {
                var haystack = $"{entity.Name} {entity.Activity} {requestText}";
                var term = crit.Keywords.FirstOrDefault(k => Matches(haystack, k));
                if (term is null) continue;
                findings.Add(new Finding("exclusion", "flag", entity.Name, $"matches '{term}' under criterion {crit.Id}: {crit.Text}",
                    source, "exclusion", CriterionId: crit.Id));
                seen.Add((crit.Id, entity.Name));
            }

        if (llm is { IsConfigured: true } && annexure.Criteria.Count > 0) // the model judges criteria without keywords
        {
            var prompt = Resources.Fill(Resources.Text("compliance", "prompts", "exclusion.md"), new Dictionary<string, string>
            {
                ["project"] = projectText.Length > 0 ? projectText : "(no project description)",
                ["entities"] = string.Join("\n", entities.Select(e => $"- {e.Role}: {e.Name}. Activity: {(e.Activity.Length > 0 ? e.Activity : "not stated")}")),
                ["version"] = annexure.Version,
                ["criteria"] = string.Join("\n", annexure.Criteria.Select(c => $"{c.Id}. {c.Text}")),
            });
            var assessment = await llm.ParseAsync<ExclusionAssessment>(SystemPrompt(), prompt, ct);
            var known = annexure.Criteria.ToDictionary(c => c.Id);
            var client = entities.FirstOrDefault(e => e.Role == "client")?.Name ?? "project";
            foreach (var hit in assessment.Hits)
            {
                if (!known.TryGetValue(hit.CriterionId, out var crit) || seen.Contains((crit.Id, client))) continue;
                if (hit.Applies)
                    findings.Add(new Finding("exclusion", "flag", client,
                        $"criterion {crit.Id}: {crit.Text}. {hit.Reason} Evidence: {hit.Evidence}", source, "exclusion", CriterionId: crit.Id));
                else if (!string.IsNullOrWhiteSpace(hit.ToConfirm))
                    findings.Add(new Finding("exclusion", "note", client,
                        $"criterion {crit.Id}: {crit.Text}. To confirm: {hit.ToConfirm}", source, "exclusion", CriterionId: crit.Id));
            }
        }
        return findings;
    }

    // ---- check 2: know your customer ----------------------------------------------------------------
    public static (bool Needed, string Reason) KycNeeded(IReadOnlyDictionary<string, string> fields, ComplianceRules rules)
    {
        foreach (var rule in rules.Kyc.SkipWhen)
            if (rule == "existing_customer_recent_kyc" && Yes(fields.GetValueOrDefault("recent_kyc")))
                return (false, "existing customer with a recent KYC check (rule existing_customer_recent_kyc)");
        return (true, "");
    }

    private static bool IsUrl(string s) => s.StartsWith("http://") || s.StartsWith("https://");

    /// <summary>Registration numbers compared by their number groups: "K2020/000001/07", "2020-000001-07" and
    /// "2020/000001/7" are the same company.</summary>
    public static string NormRegistration(string? s) =>
        string.Join("/", System.Text.RegularExpressions.Regex.Matches(s ?? "", @"\d+").Select(m => m.Value.TrimStart('0') is { Length: > 0 } v ? v : "0"));

    public static async Task<List<Finding>> KycCheckAsync(IReadOnlyList<Entity> entities, ComplianceRules rules,
        IReadOnlyList<IKycProvider> providers, string contract = "unknown", CancellationToken ct = default)
    {
        var categories = rules.Kyc.Categories.ToHashSet();
        var flagCats = rules.ContractType.Rule(contract).FlagCategories.Concat(rules.Kyc.AlwaysFlag).ToHashSet();
        var findings = new List<Finding>();
        foreach (var entity in entities.Where(e => rules.ApplyTo.Contains(e.Role)))
            foreach (var provider in providers)
                foreach (var hit in await provider.CheckAsync(entity, ct))
                {
                    if (!categories.Contains(hit.Category)) continue;
                    bool confirmed;
                    string why;
                    if (IsUrl(hit.Source)) // online research: supplementary, a note unless the rules allow flags
                    {
                        confirmed = !hit.Summary.StartsWith("[unconfirmed]");
                        why = confirmed ? "" : ", possibly another company";
                        if (confirmed && !rules.Kyc.OnlineResearch.CanFlag)
                        {
                            findings.Add(new Finding("kyc", "note", entity.Name,
                                $"{hit.Category}: {hit.Summary} (online research, supplementary to SearchWorks)",
                                hit.Source, hit.Category, hit.SourceDate));
                            continue;
                        }
                    }
                    else // report: a different registration number means another company; a missing one fails closed
                    {
                        var hitReg = NormRegistration(hit.Registration);
                        var ownReg = NormRegistration(entity.Registration);
                        var unknown = hitReg.Length == 0 || ownReg.Length == 0;
                        var always = rules.Kyc.AlwaysFlag.Contains(hit.Category);
                        confirmed = !rules.Kyc.RequireIdentifierMatch || hitReg == ownReg || (unknown && always);
                        why = confirmed
                            ? (unknown && rules.Kyc.RequireIdentifierMatch ? ", registration number not in the report: to confirm" : "")
                            : unknown ? ", name match without a registration number" : ", name match with a different registration number";
                    }
                    var weighs = flagCats.Contains(hit.Category);
                    var severity = confirmed && weighs ? "flag" : "note";
                    if (confirmed && !weighs) why = $", a note under contract type {contract.Replace('_', ' ')}";
                    var detail = hit.Category + (hit.Summary.Length > 0 ? $": {hit.Summary}" : " hit") + why;
                    findings.Add(new Finding("kyc", severity, entity.Name, detail, hit.Source, hit.Category, hit.SourceDate));
                }
        return findings;
    }

    // ---- the verdict ----------------------------------------------------------------------------------
    /// <summary>The issue for Monday, Slack and the workflow state (ADR-41): categories and counts only. The KYC
    /// details stay in the check document; the Annexure A criterion text is not personal and may be named.</summary>
    private static string Issue(IReadOnlyList<Finding> findings)
    {
        var flags = findings.Where(f => f.Severity == "flag").ToList();
        if (flags.Count == 0) return "";
        var parts = new List<string>();
        var exclusions = flags.Where(f => f.Kind == "exclusion").Select(f => f.CriterionId).Distinct().ToList();
        if (exclusions.Count > 0)
            parts.Add($"exclusion: Annexure A criterion {string.Join(", ", exclusions)}");
        var kyc = flags.Where(f => f.Kind == "kyc").GroupBy(f => f.Category).Select(g => $"{g.Key} ({g.Count()})").ToList();
        if (kyc.Count > 0) parts.Add($"KYC: {string.Join(", ", kyc)}");
        return $"{flags.Count} flag(s), {string.Join("; ", parts)}. Details in the check document.";
    }

    private static string TemplateReasons(string status, IReadOnlyList<Finding> findings, Annexure annexure, bool kycRan,
                                          string kycReason, string contract)
    {
        var checks = $"Exclusion check against {annexure.Name} (version {annexure.Version})" +
            (kycRan ? "; KYC check (SearchWorks report, online research as notes)" : $"; KYC skipped: {kycReason}");
        if (status == "clear")
        {
            var notes = findings.Count(f => f.Severity == "note");
            return $"CLEAR. {checks}. No Annexure A criterion applies and no KYC finding weighs as a flag under contract type {contract.Replace('_', ' ')}."
                   + (notes > 0 ? $" {notes} note(s) for the representative to read." : "");
        }
        var lines = new List<string> { $"FLAG. {checks}." };
        lines.AddRange(findings.Where(f => f.Severity == "flag")
            .Select(f => $"- {f.Kind.ToUpperInvariant()} {f.Entity}: {f.Detail} (source: {f.Source})"));
        return string.Join("\n", lines);
    }

    public static async Task<ComplianceRun> RunAsync(IReadOnlyList<Entity> entities, IKycProvider? provider = null,
        ComplianceRules? rules = null, Project? project = null, Annexure? annexure = null, IKycProvider? research = null,
        IReadOnlyDictionary<string, string>? fields = null, ILlm? llm = null, CancellationToken ct = default)
    {
        rules ??= ComplianceRules.Load();
        annexure ??= AnnexureLoader.Fallback(rules);
        project ??= new Project();
        fields ??= new Dictionary<string, string>();
        var contract = ContractKey(project.ContractType, rules);

        var findings = await ExclusionCheckAsync(entities, rules, annexure, project, llm, ct);
        var (kycRan, kycReason) = KycNeeded(fields, rules);
        var providers = new List<IKycProvider> { provider ?? new NoKycHits() };
        if (research is not null) providers.Add(research);
        if (kycRan) findings.AddRange(await KycCheckAsync(entities, rules, providers, contract, ct));

        var status = findings.Any(f => f.Severity == "flag" && rules.HardStopOn.Contains(f.Kind)) ? "flag" : "clear";
        string reasons;
        if (llm is { IsConfigured: true })
        {
            var prompt = Resources.Fill(Resources.Text("compliance", "prompts", "verdict.md"), new Dictionary<string, string>
            {
                ["status"] = status.ToUpperInvariant(),
                ["contract_type"] = contract.Replace('_', ' '),
                ["checks"] = "exclusion" + (kycRan ? ", KYC" : $" (KYC skipped: {kycReason})"),
                ["version"] = annexure.Version,
                ["findings"] = findings.Count == 0 ? "(none)" : string.Join("\n",
                    findings.Select(f => $"- [{f.Severity}] {f.Kind} {f.Entity}: {f.Detail} (source: {f.Source})")),
            });
            reasons = await llm.CompleteAsync(SystemPrompt(), prompt, ct);
        }
        else reasons = TemplateReasons(status, findings, annexure, kycRan, kycReason, contract);

        return new ComplianceRun(status, reasons, Issue(findings), findings,
            new AnnexureInfo(annexure.Name, annexure.Version, annexure.IsFallback, annexure.Criteria.Count),
            new Dictionary<string, string> { [annexure.Name] = annexure.Version },
            new KycInfo(kycRan, kycReason), contract, rules.Version,
            DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss+00:00"));
    }

    /// <summary>What leaves the agent (ADR-41): the verdict and counts, never the KYC details themselves.</summary>
    public static ComplianceSummary PublicSummary(ComplianceRun run, string docUrl = "")
    {
        var flags = run.Findings.Where(f => f.Severity == "flag").ToList();
        return new ComplianceSummary(run.Status, Privacy.Redact(run.Issue), flags.Count, run.Findings.Count - flags.Count,
            flags.Select(f => f.Kind).Distinct().OrderBy(x => x).ToList(), run.ListVersions, run.RulesVersion,
            run.ContractType, run.Kyc.Ran, run.CheckedAt, docUrl);
    }

    // ---- inputs from the Monday item -----------------------------------------------------------------
    public static IReadOnlyList<Entity> EntitiesFromFields(IReadOnlyDictionary<string, string> fields)
    {
        string F(string k) => fields.GetValueOrDefault(k) ?? "";
        var list = new List<Entity>
        {
            new("client", F("company_name"), NullIfEmpty(F("company_registration")), F("activity"), Yes(F("private_individual"))),
        };
        var parent = F("parent_company").Trim();
        if (parent.Length > 0 && parent.ToLowerInvariant() is not ("none" or "n/a" or "-"))
            list.Add(new Entity("parent", parent, NullIfEmpty(F("parent_registration")), F("activity")));
        return list;
    }

    public static Project ProjectFromFields(IReadOnlyDictionary<string, string> fields)
    {
        string F(string k) => fields.GetValueOrDefault(k) ?? "";
        return new Project
        {
            SiteName = F("site_name"),
            SiteId = F("site_id"),
            Description = F("project_description"),
            ProjectType = F("project_type"),
            Location = F("location"),
            ScreeningType = F("screening_type"),
            ContractType = F("contract_type"),
            Funder = F("funder"),
        };
    }

    private static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;
}
