using Microsoft.Agents.AI.Workflows;
using Sae.Screening.Core;
using Sae.Screening.Core.Documents;
using Sae.Screening.Core.Domain;
using Sae.Screening.Spatial;

namespace Sae.Screening.Workflow.Steps;

/// <summary>The plan the rep approves: project, compliance approach, spatial model, DFFE yes or no.</summary>
public sealed class Plan(Deps d) : StepExecutor<Step, Step>("plan", d)
{
    public static List<(string Heading, string Body)> Sections(ScreeningState s)
    {
        var ground = s.Field("screening_type") == "ground_mount";
        var rules = Resources.Yaml<Dictionary<string, object>>("compliance", "rules.yaml");
        var catalogue = LayerCatalogue.Load();
        return
        [
            ("Project summary", $"{s.Field("site_name")} ({s.Field("site_id")}), {s.Field("screening_type")}, client " +
                                $"{s.Field("company_name")}, footprint {s.Field("footprint")}, area " +
                                $"{(s.SiteAreaHa is { } ha ? $"{ha:0.0} ha" : "to confirm")}."),
            ("Compliance and KYC", "Runs first. Exclusion check against Annexure A, and the KYC check (the SearchWorks report) " +
                                   $"on the client and its parent. Contract type: {(s.Field("contract_type") is { Length: > 0 } c ? c : "to confirm")}. " +
                                   $"A flag goes to EXCO before anything else runs. Rules version {rules["version"]}."),
            ("Spatial model", $"Standard model, catalogue version {catalogue.Version}: " +
                              string.Join(", ", catalogue.Layers.Select(l => l.Name)) + ". National layers plus the site's province."),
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
        return new HumanAsk(Waits.PlanApproval, s.ScreeningId, s.PlanDocUrl ?? "");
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
