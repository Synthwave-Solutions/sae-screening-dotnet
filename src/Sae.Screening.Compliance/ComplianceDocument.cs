using Sae.Screening.Core.Documents;
using Sae.Screening.Core.Domain;

namespace Sae.Screening.Compliance;

/// <summary>
/// The Compliance and KYC check document (ADR-32): a separate annex in the screening's SharePoint folder. Sections
/// follow the design board: verdict, project and customer, exclusion check, KYC findings, basis for the verdict,
/// and the EXCO decision once it is in. Personal data lives here and nowhere else (ADR-40).
/// </summary>
public static class ComplianceDocument
{
    public const string FileName = "Compliance and KYC check.docx";
    public const string Folder = "04 Compliance";

    private static string F(IReadOnlyDictionary<string, string> f, string k, string fallback = "") =>
        f.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v : fallback;

    public static byte[] Build(ComplianceRun run, IReadOnlyDictionary<string, string> fields, ExcoDecision? decision = null)
    {
        var d = new DocxBuilder()
            .Title($"Compliance and KYC check: {F(fields, "company_name")}")
            .Paragraph($"Screening {F(fields, "site_name")} ({F(fields, "site_id")}). Prepared by the Compliance and KYC agent on " +
                       $"{run.CheckedAt}. Annex to the screening report. Contains personal information where a private " +
                       "individual was checked: do not forward.");

        d.Heading("1. Verdict").Paragraph(run.Status.ToUpperInvariant(), bold: true);
        if (run.Issue.Length > 0) d.Paragraph($"Issue for EXCO: {run.Issue}");

        d.Heading("2. Project and customer").Table(["Field", "Value"],
        [
            ["Client", F(fields, "company_name")],
            ["Registration", F(fields, "company_registration")],
            ["Parent company", F(fields, "parent_company", "none")],
            ["Contract type", F(fields, "contract_type", "not stated")],
            ["Project", F(fields, "project_description", F(fields, "project_type"))],
            ["Funder", F(fields, "funder", "not stated")],
        ]);

        var a = run.Annexure;
        d.Heading("3. Exclusion check").Paragraph($"Checked against {a.Name}, version {a.Version} ({a.Criteria} criteria)." +
            (a.IsFallback ? " Annexure A could not be read: the built-in fallback list was used. A person must check Annexure A." : ""));
        var ex = run.Findings.Where(f => f.Kind == "exclusion").ToList();
        if (ex.Count > 0)
            d.Table(["Result", "Criterion", "Detail", "Source"], ex.Select(f => (IReadOnlyList<string?>)[f.Severity.ToUpperInvariant(), f.CriterionId, f.Detail, f.Source]));
        else d.Paragraph("No criterion applies.");

        d.Heading("4. KYC findings");
        if (!run.Kyc.Ran) d.Paragraph($"KYC not run: {run.Kyc.SkippedReason}.");
        else
        {
            var kyc = run.Findings.Where(f => f.Kind == "kyc").ToList();
            if (kyc.Count > 0)
                d.Table(["Result", "Entity", "Category", "Finding", "Source", "Date"],
                    kyc.Select(f => (IReadOnlyList<string?>)[f.Severity.ToUpperInvariant(), f.Entity, f.Category, f.Detail, f.Source, f.SourceDate]));
            else d.Paragraph("No findings in the SearchWorks report or online research.");
            d.Paragraph($"Contract type weighed as: {run.ContractType.Replace('_', ' ')}.");
        }

        d.Heading("5. Basis for the verdict");
        foreach (var line in run.Reasons.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)) d.Paragraph(line);

        d.Heading("6. EXCO decision");
        if (decision is not null) DecisionTable(d, decision);
        else d.Paragraph(run.Status == "flag" ? "Waiting for EXCO." : "Not needed: clear.");

        d.Paragraph($"Rules version {run.RulesVersion}.");
        return d.ToBytes();
    }

    /// <summary>Append the EXCO decision to the saved document (the KYC details are not kept anywhere else to rebuild it).</summary>
    public static byte[] AddDecision(byte[] docx, ExcoDecision decision) =>
        DocxBuilder.Append(docx, d => DecisionTable(d.Heading("EXCO decision (recorded)"), decision));

    private static void DecisionTable(DocxBuilder d, ExcoDecision x) =>
        d.Table(["Decision", "By", "When", "Grounds", "Where"],
        [
            [x.Decision.Replace('_', ' '), x.By, x.At, string.IsNullOrWhiteSpace(x.Grounds) ? "none given" : x.Grounds,
             string.IsNullOrWhiteSpace(x.Permalink) ? x.Channel : x.Permalink],
        ]);

    /// <summary>ADR-34: what EXCO always asks for. No personal data (ADR-40).</summary>
    public static string ExcoMessage(IReadOnlyDictionary<string, string> fields, ComplianceSummary summary, string docUrl) =>
        Privacy.Redact(
            $"*Compliance flag: {F(fields, "company_name")}* ({F(fields, "site_name")}, {F(fields, "site_id")})\n" +
            $"*Contract:* {F(fields, "contract_type", "contract type not stated")}\n" +
            $"*Project:* {F(fields, "project_description", F(fields, "project_type", "no description"))}\n" +
            $"*Issue:* {summary.Issue}\n" +
            $"*Check document:* {docUrl}\n" +
            "Reply in this thread: an okay lets the screening continue as an exception; " +
            "'not compliant' closes it. Grounds are logged when you give them.");
}
