using Microsoft.Agents.AI.Workflows;
using Sae.Screening.Core.Domain;

namespace Sae.Screening.Workflow;

/// <summary>Starts a screening for a new Monday item.</summary>
public sealed record StartScreening(string ItemId, string BoardId);

/// <summary>What a finished screening returns: the proposed outcome (the rep decides) and its reasons.</summary>
public sealed record ScreeningOutcome(string ScreeningId, string Outcome, IReadOnlyList<string> Reasons, string ComplianceIssue = "");

/// <summary>The message between steps. The screening itself lives in the workflow's shared state.</summary>
public sealed record Step(string Route);

/// <summary>What the workflow asks a person, through a request port (the run pauses and is checkpointed).</summary>
/// <param name="Allowed">Monday user ids that may answer (empty = anyone on the item).</param>
public sealed record HumanAsk(string Kind, string ScreeningId, string Detail = "", IReadOnlyList<string>? Allowed = null);

/// <summary>A person's answer: from a Monday comment, a Slack thread reply, or the polling job.</summary>
public sealed record HumanAnswer(string Kind, bool Approved = false, string Feedback = "", string Decision = "",
                                 string By = "", string At = "", string Grounds = "", string Channel = "monday",
                                 string Permalink = "")
{
    public ExcoDecision ToExco() => new(Decision, By, At, Grounds, Channel, Permalink);
}

/// <summary>The three waits (ADR-01, the missing information loop, ADR-04/ADR-35).</summary>
public static class Waits
{
    public const string MissingInfo = "missing_info";
    public const string Assignment = "assignment";
    public const string PlanApproval = "plan_approval";
    public const string XcoDecision = "xco_decision";

    public static RequestPort Port(string kind) => RequestPort.Create<HumanAsk, HumanAnswer>(kind);
}

/// <summary>The screening in the workflow's shared state, in one scope every step can read.</summary>
public static class Shared
{
    private const string Scope = "screening";
    private const string Key = "state";

    public static async ValueTask<ScreeningState> LoadAsync(IWorkflowContext ctx, CancellationToken ct) =>
        await ctx.ReadStateAsync<ScreeningState>(Key, Scope, ct) ?? new ScreeningState();

    public static ValueTask SaveAsync(IWorkflowContext ctx, ScreeningState s, CancellationToken ct) =>
        ctx.QueueStateUpdateAsync(Key, s, Scope, ct);
}
