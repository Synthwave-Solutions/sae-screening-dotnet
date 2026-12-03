using Sae.Screening.Compliance;
using Sae.Screening.Core.Config;
using Sae.Screening.Core.Llm;
using Sae.Screening.Core.Ports;
using Sae.Screening.Spatial;

namespace Sae.Screening.Workflow;

/// <summary>Everything the steps need from the outside world, injected once when the workflow is built.</summary>
public sealed class Deps(Connectors connectors, ScreeningOptions options, ILlm llm, ILayerSource? layers = null, IAuditSink? audit = null,
                         Sae.Screening.Dffe.DffeClient? dffe = null)
{
    /// <summary>The DFFE backend client; null keeps the PDF-only route (the report in 03 DFFE).</summary>
    public Sae.Screening.Dffe.DffeClient? Dffe { get; } = dffe;
    public Connectors C { get; } = SignedMonday.Wrap(connectors); // every comment carries the agent marker
    public ScreeningOptions Options { get; } = options;
    public ILlm Llm { get; } = llm;
    public ComplianceService Compliance { get; } = new(connectors, options, llm);
    public SpatialService Spatial { get; } = new(layers);
    public IAuditSink Audit { get; } = audit ?? new ConsoleAudit();
}

/// <summary>Per step audit record (technical plan, section 5): screening, step, status, time, latency.</summary>
public interface IAuditSink { void Write(AuditRecord record); }

public sealed record AuditRecord(string ScreeningId, string Step, string Status, DateTimeOffset At, double LatencyMs, string? Detail = null);

public sealed class ConsoleAudit : IAuditSink
{
    public void Write(AuditRecord r) => Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(r));
}

public sealed class MemoryAudit : IAuditSink
{
    public List<AuditRecord> Records { get; } = [];
    public void Write(AuditRecord r) { lock (Records) Records.Add(r); }
}
