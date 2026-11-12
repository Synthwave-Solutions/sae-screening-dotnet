using System.Collections.Concurrent;
using Microsoft.Agents.AI.Workflows;
using Sae.Screening.Workflow.Storage;

namespace Sae.Screening.Workflow;

public sealed record RunResult(string ItemId, string? WaitingFor, bool Finished, bool Ignored = false, string? Error = null);

/// <summary>
/// Starts and resumes screenings. Each Monday item is one workflow session: the run goes until it needs a person
/// (a request port), is checkpointed, and ends. A webhook answer later resumes it from the latest checkpoint.
/// One run at a time per item (a Slack event and the polling job cannot both resume it). Run one replica: the lock
/// is in process (see docs/operations.md).
/// A failed step is never silent (R-152): the item gets a comment, and <see cref="RetryAsync"/> continues from the
/// last checkpoint, so nothing that already happened (plan approval, EXCO decision) is asked again.
/// </summary>
public sealed class ScreeningRunner(Deps deps, CheckpointManager checkpoints, IScreeningIndex index)
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new();

    public IScreeningIndex Index => index;

    private static SemaphoreSlim Gate(string itemId) => Locks.GetOrAdd(itemId, _ => new SemaphoreSlim(1, 1));

    public async Task<RunResult> StartAsync(string itemId, string boardId, CancellationToken ct = default)
    {
        var gate = Gate(itemId);
        await gate.WaitAsync(ct);
        try
        {
            if (await index.GetAsync(itemId, ct) is { } existing) // already started: a retry, not a restart, continues it
                return new RunResult(itemId, existing.WaitingFor, existing.Finished, Ignored: true, existing.Error);
            await using var run = await InProcessExecution.RunStreamingAsync(ScreeningWorkflow.Build(deps),
                new StartScreening(itemId, boardId), checkpoints, itemId, ct);
            return await DriveAsync(run, itemId, null, null, ct);
        }
        finally { gate.Release(); }
    }

    /// <summary>Resume with a person's answer. Ignored when the screening does not wait for this kind of answer.</summary>
    public async Task<RunResult> ResumeAsync(string itemId, HumanAnswer answer, CancellationToken ct = default)
    {
        var gate = Gate(itemId);
        await gate.WaitAsync(ct);
        try
        {
            var status = await index.GetAsync(itemId, ct);
            if (status?.WaitingFor != answer.Kind) return new RunResult(itemId, status?.WaitingFor, status?.Finished ?? false, Ignored: true);
            var checkpoint = await checkpoints.GetLatestCheckpointAsync(itemId, ct)
                             ?? throw new InvalidOperationException($"no checkpoint for screening {itemId}");
            await using var run = await InProcessExecution.ResumeStreamingAsync(ScreeningWorkflow.Build(deps), checkpoint, checkpoints, ct);
            return await DriveAsync(run, itemId, answer, status, ct);
        }
        finally { gate.Release(); }
    }

    /// <summary>After a failure is fixed: continue from the latest checkpoint (the failed step runs again).</summary>
    public async Task<RunResult> RetryAsync(string itemId, CancellationToken ct = default)
    {
        var gate = Gate(itemId);
        await gate.WaitAsync(ct);
        try
        {
            var status = await index.GetAsync(itemId, ct);
            if (status?.Error is null) return new RunResult(itemId, status?.WaitingFor, status?.Finished ?? false, Ignored: true);
            var checkpoint = await checkpoints.GetLatestCheckpointAsync(itemId, ct)
                             ?? throw new InvalidOperationException($"no checkpoint for screening {itemId}");
            await using var run = await InProcessExecution.ResumeStreamingAsync(ScreeningWorkflow.Build(deps), checkpoint, checkpoints, ct);
            return await DriveAsync(run, itemId, null, status, ct);
        }
        finally { gate.Release(); }
    }

    public Task<ScreeningStatus?> StatusAsync(string itemId, CancellationToken ct = default) => index.GetAsync(itemId, ct);

    /// <summary>Remember the compliance issue after monitoring, so an unchanged issue is not raised every week.</summary>
    public async Task SetLastIssueAsync(string itemId, string issue, CancellationToken ct = default)
    {
        var s = await index.GetAsync(itemId, ct) ?? new ScreeningStatus(itemId, null, "", true, null, DateTimeOffset.UtcNow);
        await index.SetAsync(s with { LastIssue = issue }, ct);
    }

    private async Task<RunResult> DriveAsync(StreamingRun run, string itemId, HumanAnswer? answer, ScreeningStatus? before, CancellationToken ct)
    {
        var answered = false;
        string? waitingFor = null, detail = "", error = null, failedStep = null;
        IReadOnlyList<string>? allowed = null;
        var finished = false;
        string? outcome = null, issue = before?.LastIssue;
        await foreach (var ev in run.WatchStreamAsync(ct))
        {
            if (ev is RequestInfoEvent req && req.Request.TryGetDataAs<HumanAsk>(out var ask) && ask is not null)
            {
                if (answer is not null && !answered && ask.Kind == answer.Kind)
                {
                    await run.SendResponseAsync(req.Request.CreateResponse(answer));
                    answered = true;
                    continue;
                }
                (waitingFor, detail, allowed) = (ask.Kind, ask.Detail, ask.Allowed);
                break;
            }
            if (ev is WorkflowOutputEvent output)
            {
                finished = true;
                if (output.Data is ScreeningOutcome o) (outcome, issue) = (o.Outcome, o.ComplianceIssue);
                break;
            }
            if (ev is ExecutorFailedEvent failed)
            {
                failedStep = failed.ExecutorId;
                error = Short(failed.Data);
                break;
            }
            if (ev is WorkflowErrorEvent wfError)
            {
                error = Short(wfError.Data);
                break;
            }
        }
        var since = waitingFor is not null && before?.WaitingFor == waitingFor ? before.WaitingSince : DateTimeOffset.UtcNow;
        await index.SetAsync(new ScreeningStatus(itemId, waitingFor, detail ?? "", finished, outcome, DateTimeOffset.UtcNow,
            error is null ? null : $"{failedStep ?? "workflow"}: {error}", allowed, issue, waitingFor is null ? null : since), ct);
        if (error is not null)
        {
            try
            {
                await deps.C.Monday.CommentAsync(itemId, $"The screening stopped at step {failedStep ?? "unknown"}: {error}. " +
                                                         "IT can retry it once the cause is fixed; nothing done so far is repeated.", null, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException) { /* Monday itself may be the cause; the status keeps the error */ }
        }
        return new RunResult(itemId, waitingFor, finished, Error: error);
    }

    /// <summary>A short error for the status and the comment: the exception type and first line, no stack trace or paths.</summary>
    private static string Short(object? data)
    {
        var text = data is Exception e ? $"{e.GetType().Name}: {e.Message}" : data?.ToString() ?? "error";
        var line = text.Split('\n')[0].Trim();
        return line.Length > 200 ? line[..200] : line;
    }
}
