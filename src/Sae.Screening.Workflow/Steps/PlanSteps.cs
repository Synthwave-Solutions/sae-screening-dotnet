using Microsoft.Agents.AI.Workflows;
using Sae.Screening.Core;
using Sae.Screening.Core.Documents;
using Sae.Screening.Core.Domain;
using Sae.Screening.Spatial;

namespace Sae.Screening.Workflow.Steps;

/// <summary>The plan the rep approves: project, compliance approach, spatial model, DFFE yes or no.</summary>
public sealed class Plan(Deps d) : StepExecutor<Step, Step>("plan", d)
{
    /// <summary>R-026 to R-029: the project summary from the item, the checks, the layers and buffers, DFFE yes or no.</summary>
    public static List<(string Heading, string Body)> Sections(ScreeningState s)
    {
        string Or(string key) => s.Field(key) is { Length: > 0 } v ? v : "to confirm";
        var ground = s.Field("screening_type") == "ground_mount";
        var rules = Resources.Yaml<Dictionary<string, object>>("compliance", "rules.yaml");
        var catalogue = LayerCatalogue.Load();
        var layers = string.Join("; ", catalogue.Layers.Where(l => l.Id != catalogue.ProvinceLayer)
            .Select(l => l.BufferM is { } b ? $"{l.Name} ({b:0} m)" : $"{l.Name} (buffer to confirm)"));
        return
        [
            ("Project summary", $"{s.Field("site_name")} ({s.Field("site_id")}), {s.Field("screening_type")}. Client " +
                                $"{s.Field("company_name")}, parent {Or("parent_company")}. Size {s.Field("footprint")}, area " +
                                $"{(s.SiteAreaHa is { } ha ? $"{ha:0.0} ha" : "to confirm")}. Location {Or("location")}. " +
                                $"Environmental rep {s.EnvRep ?? "to confirm"}. Due date {Or("due_date")}."),
            ("Compliance and KYC", "Runs first: the exclusion check against Annexure A, and the KYC check (the SearchWorks report) " +
                                   $"on the client and its parent. Contract type: {Or("contract_type")}. " +
                                   $"A flag goes to EXCO before anything else runs. Rules version {rules["version"]}."),
            ("Spatial model", $"Standard model, catalogue version {catalogue.Version}, national layers plus the site's province. " +
                              $"Layers and buffers: {layers}. Assumptions: buffers and rules come from the catalogue only; " +
                              "a desktop hit is verified on site."),
            ("DFFE", ground ? "Triggered: ground mount, the DFFE screening report is read." : "Not triggered: rooftop screening."),
        ];
    }

    protected override async ValueTask<Step> RunAsync(Step _, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        s.PlanRevision += 1;
        var sections = Sections(s);
        if (D.Llm.IsConfigured)
        {
            var draft = string.Join("\n\n", sections.Select(x => $"{x.Heading}\n{x.Body}"));
            if (s.PlanFeedback.Length > 0) draft += $"\n\nRep feedback on the previous version:\n{s.PlanFeedback}";
            var text = await D.Llm.CompleteAsync(Resources.Text("coordinator", "plan.md"), $"Tighten this plan, keep the four headings:\n\n{draft}", ct);
            sections = [("Plan", text)];
        }
        var doc = new DocxBuilder().Title($"Screening plan: {s.Field("site_name")} (v{s.PlanRevision})");
        foreach (var (h, b) in sections) doc.Heading(h, 2).Paragraph(b);
        s.PlanDocUrl = await D.C.SharePoint.UploadAsync(s.FolderPath, $"Screening plan v{s.PlanRevision}.docx", doc.ToBytes(), ct);
        s.Log($"plan: v{s.PlanRevision} written");
        return new Step("written");
    }
}

/// <summary>Gate 1 (ADR-01): the note to the rep. The wait itself is the plan_approval request port.</summary>
public sealed class RequestApproval(Deps d) : StepExecutor<Step, HumanAsk>("request_approval", d)
{
    protected override async ValueTask<HumanAsk> RunAsync(Step _, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        await D.C.Monday.CommentAsync(s.ScreeningId,
            $"The screening plan is ready for your review: {s.PlanDocUrl}\n" +
            "Edit it in place if needed, then reply 'approved' to start, or tell me what to change.",
            s.EnvRep is { } rep ? [rep] : [], ct);
        s.Log("plan_approval: note posted");
        return new HumanAsk(Waits.PlanApproval, s.ScreeningId, s.PlanDocUrl ?? "", s.EnvRep is { } r ? [r] : null);
    }
}

public sealed class PlanDecision(Deps d) : StepExecutor<HumanAnswer, Step>("plan_decision", d)
{
    protected override ValueTask<Step> RunAsync(HumanAnswer a, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        s.PlanApproved = a.Approved;
        s.PlanFeedback = a.Feedback;
        s.Log($"plan_approval: {(a.Approved ? "approved" : "changes requested")}");
        return ValueTask.FromResult(new Step(a.Approved ? "approved" : "changes"));
    }
}
