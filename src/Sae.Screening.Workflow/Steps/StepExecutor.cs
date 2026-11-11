using System.Diagnostics;
using Microsoft.Agents.AI.Workflows;
using Sae.Screening.Core.Domain;

namespace Sae.Screening.Workflow.Steps;

/// <summary>
/// A step of the Coordinator: loads the screening from the shared state, does its work, saves it, writes an
/// audit record. Side effects (comments, uploads, Slack) sit in the step before each wait, so a resumed run
/// never repeats them.
/// </summary>
public abstract class StepExecutor<TIn, TOut>(string id, Deps deps) : Executor<TIn, TOut>(id)
{
    protected Deps D { get; } = deps;
    private readonly string _name = id;

    public sealed override async ValueTask<TOut> HandleAsync(TIn input, IWorkflowContext ctx, CancellationToken ct = default)
    {
        var s = await Shared.LoadAsync(ctx, ct);
        var sw = Stopwatch.StartNew();
        var status = "ok";
        string? detail = null;
        try
        {
            var output = await RunAsync(input, s, ctx, ct);
            await Shared.SaveAsync(ctx, s, ct);
            if (output is HumanAsk ask) { status = "waiting_for_human"; detail = ask.Kind; }
            return output;
        }
        catch (Exception e)
        {
            status = "error";
            detail = e.Message;
            throw;
        }
        finally
        {
            D.Audit.Write(new AuditRecord(s.ScreeningId, _name, status, DateTimeOffset.UtcNow, sw.Elapsed.TotalMilliseconds, detail));
        }
    }

    protected abstract ValueTask<TOut> RunAsync(TIn input, ScreeningState s, IWorkflowContext ctx, CancellationToken ct);
}
