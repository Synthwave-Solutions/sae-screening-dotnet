using Microsoft.Agents.AI.Workflows;
using Sae.Screening.Compliance;
using Sae.Screening.Core.Documents;
using Sae.Screening.Core.Domain;

namespace Sae.Screening.Workflow.Steps;

/// <summary>
/// Compliance and KYC (session 3, ADR-26 to ADR-43). Both checks, the check document in 04 Compliance, a note
/// with the link. On a flag: the flagged lane, Rethabile tagged, and the EXCO Slack channel with the document.
/// </summary>
public sealed class ComplianceFirst(Deps d) : StepExecutor<Step, Step>("compliance_first", d)
{
    protected override async ValueTask<Step> RunAsync(Step _, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        var c = D.C;
        await c.Monday.MoveToLaneAsync(s.ScreeningId, Lanes.Compliance, ct);
        var check = await D.Compliance.RunAsync(s.Fields, s.FolderPath, ct);
        var summary = check.Summary;
        await c.Monday.SetLinkAsync(s.ScreeningId, "compliance_check", check.DocUrl, "Compliance and KYC check", ct);

        if (summary.Status == "clear")
        {
            await c.Monday.CommentAsync(s.ScreeningId, $"Compliance and KYC check done: CLEAR. Document: {check.DocUrl}", null, ct);
            s.Compliance = summary;
            s.Log("compliance_first: clear");
            return new Step("clear");
        }

        var rethabile = D.Options.XcoEscalationUserId is { Length: > 0 } u ? new[] { u } : [];
        await c.Monday.MoveToLaneAsync(s.ScreeningId, Lanes.Flagged, ct);
        await c.Monday.CommentAsync(s.ScreeningId, Privacy.Redact(
            $"Compliance and KYC check done: FLAG. {summary.Issue}\nDocument: {check.DocUrl}\n" +
            "Raised in the EXCO Slack channel. EXCO decides there; an okay continues the screening as an exception."), rethabile, ct);
        SlackThread? thread = null;
        try
        {
            thread = await c.Slack.PostFlagAsync(ComplianceDocument.ExcoMessage(s.Fields, summary, check.DocUrl), s.ScreeningId, ct);
            var doc = await c.SharePoint.ReadAsync($"{s.FolderPath}/{ComplianceDocument.Folder}", ComplianceDocument.FileName, ct);
            await c.Slack.UploadAsync(thread.Ts, ComplianceDocument.FileName, doc, "", ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            await c.Monday.CommentAsync(s.ScreeningId, $"Could not post in the EXCO Slack channel ({e.GetType().Name}). " +
                                                       "Reply here instead: an okay continues, 'not compliant' closes.", rethabile, ct);
        }
        s.Compliance = summary with { Slack = thread };
        s.Log("compliance_first: flag");
        return new Step("flag");
    }
}

/// <summary>Gate 2: only the wait. Resumed by the Slack thread, a Monday comment or the polling job.</summary>
public sealed class AskExco(Deps d) : StepExecutor<Step, HumanAsk>("xco_wait", d)
{
    protected override ValueTask<HumanAsk> RunAsync(Step _, ScreeningState s, IWorkflowContext ctx, CancellationToken ct) =>
        ValueTask.FromResult(new HumanAsk(Waits.XcoDecision, s.ScreeningId, s.Compliance?.Slack?.Ts ?? "",
            D.Options.MondayExcoApprovers is { Count: > 0 } m ? m : null)); // a Monday decision only from the named approvers
}

/// <summary>ADR-35: the decision, who, when and the grounds, logged on Monday, in the document and in the thread.</summary>
public sealed class RecordDecision(Deps d) : StepExecutor<HumanAnswer, Step>("record_decision", d)
{
    protected override async ValueTask<Step> RunAsync(HumanAnswer a, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        if (a.Decision is not ("exception" or "not_compliant")) throw new InvalidOperationException($"unknown EXCO decision {a.Decision}");
        var decision = a.ToExco();
        s.Exco = decision;
        var label = a.Decision == "exception" ? "exception granted" : "not compliant";
        await D.C.Monday.CommentAsync(s.ScreeningId, Privacy.Redact(
            $"EXCO decision: {label}, by {(a.By.Length > 0 ? a.By : "EXCO")} on {(a.At.Length > 0 ? a.At : "today")} " +
            $"(via {a.Channel}). Grounds: {(a.Grounds.Length > 0 ? a.Grounds : "none given")}."), null, ct);
        var folder = $"{s.FolderPath}/{ComplianceDocument.Folder}";
        try
        {
            var doc = await D.C.SharePoint.ReadAsync(folder, ComplianceDocument.FileName, ct);
            await D.C.SharePoint.UploadAsync(folder, ComplianceDocument.FileName, ComplianceDocument.AddDecision(doc, decision), ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            await D.C.Monday.CommentAsync(s.ScreeningId, "Note: the check document could not be updated with the decision; it is logged here.", null, ct);
        }
        if (s.Compliance?.Slack is { } t)
        {
            try { await D.C.Slack.ReplyAsync(t.Ts, $"Logged: {label}. {(a.Decision == "exception" ? "The screening continues." : "The item is closed.")}", ct); }
            catch (Exception e) when (e is not OperationCanceledException) { s.Log($"record_decision: slack reply failed ({e.GetType().Name})"); }
        }
        s.Log($"record_decision: {a.Decision}");
        return new Step(a.Decision);
    }
}

public sealed class CloseNotCompliant(Deps d) : StepExecutor<Step, ScreeningOutcome>("close_not_compliant", d)
{
    protected override async ValueTask<ScreeningOutcome> RunAsync(Step _, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        await D.C.Monday.MoveToLaneAsync(s.ScreeningId, Lanes.FinishedNotCompliant, ct);
        await D.C.Monday.CommentAsync(s.ScreeningId, "Closed: not compliant, by EXCO decision.", null, ct);
        s.Outcome = "not_compliant";
        s.Log("closed: not compliant");
        var outcome = new ScreeningOutcome(s.ScreeningId, "not_compliant", [s.Exco?.Grounds ?? ""]);
        await ctx.YieldOutputAsync(outcome, ct);
        return outcome;
    }
}
