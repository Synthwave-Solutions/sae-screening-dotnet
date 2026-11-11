using System.Collections.Concurrent;
using Microsoft.Agents.AI.Workflows;
using Sae.Screening.Workflow.Storage;

namespace Sae.Screening.Workflow;

public sealed record RunResult(string ItemId, string? WaitingFor, bool Finished, bool Ignored = false, string? Error = null);

/// <summary>
/// Starts and resumes screenings. Each Monday item is one workflow session: the run goes until it needs a person
/// (a request port), is checkpointed, and ends. A webhook answer later resumes it from the latest checkpoint.
/// One screening runs at a time per item (a Slack event and the polling job cannot both resume it).
/// </summary>
public sealed class ScreeningRunner(Deps deps, CheckpointManager checkpoints, IScreeningIndex index)
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new();

    public IScreeningIndex Index => index;

    public async Task<RunResult> StartAsync(string itemId, string boardId, CancellationToken ct = default)
    {
        var gate = Locks.GetOrAdd(itemId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (await index.GetAsync(itemId, ct) is { } existing && !existing.Finished && existing.Error is null)
                return new RunResult(itemId, existing.WaitingFor, false, Ignored: true);
            await using var run = await InProcessExecution.RunStreamingAsync(ScreeningWorkflow.Build(deps),
                new StartScreening(itemId, boardId), checkpoints, itemId, ct);
            return await DriveAsync(run, itemId, null, ct);
        }
        finally { gate.Release(); }
    }

    /// <summary>Resume with a person's answer. Ignored when the screening is not waiting for this kind of answer.</summary>
    public async Task<RunResult> ResumeAsync(string itemId, HumanAnswer answer, CancellationToken ct = default)
    {
        var gate = Locks.GetOrAdd(itemId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var status = await index.GetAsync(itemId, ct);
            if (status?.WaitingFor != answer.Kind) return new RunResult(itemId, status?.WaitingFor, status?.Finished ?? false, Ignored: true);
            var checkpoint = await checkpoints.GetLatestCheckpointAsync(itemId, ct)
                             ?? throw new InvalidOperationException($"no checkpoint for screening {itemId}");
            await using var run = await InProcessExecution.ResumeStreamingAsync(ScreeningWorkflow.Build(deps), checkpoint, checkpoints, ct);
            return await DriveAsync(run, itemId, answer, ct);
        }
        finally { gate.Release(); }
    }

    public Task<ScreeningStatus?> StatusAsync(string itemId, CancellationToken ct = default) => index.GetAsync(itemId, ct);

    private async Task<RunResult> DriveAsync(StreamingRun run, string itemId, HumanAnswer? answer, CancellationToken ct)
    {
        var answered = false;
        string? waitingFor = null, detail = "", error = null;
        var finished = false;
        string? outcome = null;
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
                waitingFor = ask.Kind;
                detail = ask.Detail;
                break;
            }
            if (ev is WorkflowOutputEvent output)
            {
                finished = true;
                outcome = (output.Data as ScreeningOutcome)?.Outcome;
                break;
            }
            if (ev is WorkflowErrorEvent or ExecutorFailedEvent)
            {
                error = ev.ToString();
                break;
            }
        }
        await index.SetAsync(new ScreeningStatus(itemId, waitingFor, detail ?? "", finished, outcome, DateTimeOffset.UtcNow, error), ct);
        return new RunResult(itemId, waitingFor, finished, Error: error);
    }
}
