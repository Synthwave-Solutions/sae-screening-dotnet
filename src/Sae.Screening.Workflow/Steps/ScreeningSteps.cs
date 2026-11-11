using Microsoft.Agents.AI.Workflows;
using Sae.Screening.Core.Domain;
using Sae.Screening.Spatial;

namespace Sae.Screening.Workflow.Steps;

/// <summary>Spatial Analysis (always) and the DFFE Interpreter (ground mount only).</summary>
public sealed class Delegate(Deps d) : StepExecutor<Step, Step>("delegate", d)
{
    protected override async ValueTask<Step> RunAsync(Step _, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        await D.C.Monday.MoveToLaneAsync(s.ScreeningId, Lanes.Screening, ct);
        var spatial = await D.Spatial.RunAsync(s.SiteWkt ?? "", s.Field("screening_type"), ct);
        var url = await D.C.SharePoint.UploadAsync($"{s.FolderPath}/{SpatialDocument.Folder}", SpatialDocument.FileName,
            SpatialDocument.Build(spatial, s.Fields), ct);
        s.Spatial = spatial with { DocUrl = url };
        if (s.Field("screening_type") == "ground_mount")
        {
            var dir = $"{s.FolderPath}/03 DFFE";
            var pdfName = (await D.C.SharePoint.ListAsync(dir, ct)).FirstOrDefault(n => n.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
            var pdf = pdfName is null ? null : await D.C.SharePoint.ReadAsync(dir, pdfName, ct);
            s.Dffe = DffeInterpreter.Run(pdf, spatial);
        }
        s.Log($"delegate: spatial {spatial.Status}{(s.Dffe is null ? "" : $", dffe {s.Dffe.Status}")}");
        return new Step("composed");
    }
}

/// <summary>Fact-check, then the report with the consolidation section and a proposed outcome.</summary>
public sealed class Compose(Deps d) : StepExecutor<Step, Step>("compose", d)
{
    protected override async ValueTask<Step> RunAsync(Step _, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        await D.C.Monday.MoveToLaneAsync(s.ScreeningId, Lanes.Report, ct);
        s.FactCheck = FactChecker.Run(s);
        var report = ReportComposer.Compose(s);
        s.ReportUrl = await D.C.SharePoint.UploadAsync($"{s.FolderPath}/{ReportComposer.Folder}", ReportComposer.FileName, report.Docx, ct);
        s.Outcome = report.Outcome;
        s.OutcomeReasons = [.. report.Reasons];
        s.ReportSummary = report.Summary;
        s.Log($"compose: report drafted, proposed {report.Outcome}");
        return new Step("deliver");
    }
}

/// <summary>US-8: the summary on the item (Monday fans out to email), card to Done. The rep decides.</summary>
public sealed class Deliver(Deps d) : StepExecutor<Step, ScreeningOutcome>("deliver", d)
{
    protected override async ValueTask<ScreeningOutcome> RunAsync(Step _, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        var points = string.Concat(s.OutcomeReasons.Select(r => $"\n- {r}"));
        await D.C.Monday.CommentAsync(s.ScreeningId, $"Screening draft ready: {s.ReportUrl}\n{s.ReportSummary}{points}\nThe decision is yours.",
            s.EnvRep is { } rep ? [rep] : [], ct);
        await D.C.Monday.MoveToLaneAsync(s.ScreeningId, Lanes.Done, ct);
        s.Log("deliver: done");
        var outcome = new ScreeningOutcome(s.ScreeningId, s.Outcome ?? "conditional", s.OutcomeReasons);
        await ctx.YieldOutputAsync(outcome, ct);
        return outcome;
    }
}
