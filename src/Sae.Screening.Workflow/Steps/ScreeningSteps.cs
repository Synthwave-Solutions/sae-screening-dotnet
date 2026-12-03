using System.Text.Json;
using Microsoft.Agents.AI.Workflows;
using Sae.Screening.Core.Domain;
using Sae.Screening.Spatial;

namespace Sae.Screening.Workflow.Steps;

/// <summary>
/// Spatial Analysis (always) and the DFFE Interpreter (ground mount only). R-078: nothing here stops the screening:
/// an error in either becomes a finding for the environmental rep, and the screening continues.
/// </summary>
public sealed class Delegate(Deps d) : StepExecutor<Step, Step>("delegate", d)
{
    protected override async ValueTask<Step> RunAsync(Step _, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        await D.C.Monday.MoveToLaneAsync(s.ScreeningId, Lanes.Screening, ct);
        SpatialResult spatial;
        try { spatial = await D.Spatial.RunAsync(s.SiteWkt ?? "", s.Field("screening_type"), ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            spatial = new SpatialResult("error", "", [new SpatialFinding
            {
                Layer = "Spatial model", Result = "error", NeedsHuman = true,
                Reason = $"the spatial model could not run ({e.GetType().Name}): a person must screen the layers",
            }], e.Message.Split('\n')[0]);
        }
        var url = await D.C.SharePoint.UploadAsync($"{s.FolderPath}/{SpatialDocument.Folder}", SpatialDocument.FileName,
            SpatialDocument.Build(spatial, s.Fields), ct);
        s.Spatial = spatial with { DocUrl = url };
        if (s.Field("screening_type") == "ground_mount")
        {
            try
            {
                var dir = $"{s.FolderPath}/03 DFFE";
                var pdfName = (await D.C.SharePoint.ListAsync(dir, ct)).FirstOrDefault(n => n.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
                var pdf = pdfName is null ? null : await D.C.SharePoint.ReadAsync(dir, pdfName, ct);
                s.Dffe = null;
                var wkt = (s.SiteWkt ?? "").TrimStart();
                if (D.Dffe is not null && (wkt.StartsWith("POLYGON", StringComparison.OrdinalIgnoreCase)
                                           || wkt.StartsWith("MULTIPOLYGON", StringComparison.OrdinalIgnoreCase)))
                {
                    try
                    {
                        var live = await D.Dffe.ScreenAsync(Sae.Screening.Dffe.GeoPolygon.FromWkt(s.SiteWkt!), "Solar PV", ct);
                        s.Dffe = DffeInterpreter.FromBackend(live, pdf, spatial);
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        s.Log($"dffe: backend unavailable ({e.GetType().Name}), falling back to the PDF");
                    }
                }
                s.Dffe ??= DffeInterpreter.Run(pdf, spatial);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                s.Dffe = new DffeResult("error", new Dictionary<string, string>(), [], [], $"the DFFE report could not be read ({e.GetType().Name})");
            }
        }
        s.Log($"delegate: spatial {spatial.Status}{(s.Dffe is null ? "" : $", dffe {s.Dffe.Status}")}");
        return new Step("composed");
    }
}

/// <summary>
/// Fact-check (R-095, R-097: unsupported findings go to the rep as questions), then the report with the
/// consolidation section and a proposed outcome, plus a machine-readable result next to it (R-107).
/// </summary>
public sealed class Compose(Deps d) : StepExecutor<Step, Step>("compose", d)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    protected override async ValueTask<Step> RunAsync(Step _, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        await D.C.Monday.MoveToLaneAsync(s.ScreeningId, Lanes.Report, ct);
        s.FactCheck = FactChecker.Run(s);
        if (s.FactCheck.Status == "fail")
            await D.C.Monday.CommentAsync(s.ScreeningId, "The fact-check found findings without a source; please check them before the report is used: " +
                string.Join("; ", s.FactCheck.Unsupported), s.EnvRep is { } r ? [r] : null, ct);
        var report = ReportComposer.Compose(s);
        var folder = $"{s.FolderPath}/{ReportComposer.Folder}";
        s.ReportUrl = await D.C.SharePoint.UploadAsync(folder, ReportComposer.FileName, report.Docx, ct);
        s.Outcome = report.Outcome;
        s.OutcomeReasons = [.. report.Reasons];
        s.ReportSummary = report.Summary;
        var result = new
        {
            screening = s.ScreeningId,
            site = new { id = s.Field("site_id"), name = s.Field("site_name"), type = s.Field("screening_type"), area_ha = s.SiteAreaHa },
            outcome = s.Outcome,
            reasons = s.OutcomeReasons,
            compliance = s.Compliance is null ? null : new { s.Compliance.Status, s.Compliance.Issue, s.Compliance.DocUrl, exco = s.Exco },
            spatial = s.Spatial,
            dffe = s.Dffe,
            fact_check = s.FactCheck,
            report = s.ReportUrl,
        };
        await D.C.SharePoint.UploadAsync(folder, "Screening result.json", JsonSerializer.SerializeToUtf8Bytes(result, Json), ct);
        s.Log($"compose: report drafted, proposed {report.Outcome}");
        return new Step("deliver");
    }
}

/// <summary>
/// R-111, R-112: the outcome summary to the requester and the rep (what to include in costing, the high risks),
/// card to Done, and the screening log saved next to the report (R-132). The rep decides.
/// </summary>
public sealed class Deliver(Deps d) : StepExecutor<Step, ScreeningOutcome>("deliver", d)
{
    protected override async ValueTask<ScreeningOutcome> RunAsync(Step _, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        var lines = new List<string> { $"Screening draft ready: {s.ReportUrl}", s.ReportSummary ?? "" };
        lines.AddRange(s.OutcomeReasons.Select(r => $"- {r}"));
        var onSite = s.Spatial?.Findings.Where(f => f.OnSiteCheck).Select(f => f.Layer).ToList() ?? [];
        if (onSite.Count > 0) lines.Add($"High risks to verify on site: {string.Join(", ", onSite)}.");
        var costing = (s.Dffe?.SpecialistAssessments ?? []).Concat(s.Spatial?.Findings.SelectMany(f => f.Triggers) ?? []).Distinct().ToList();
        if (costing.Count > 0) lines.Add($"For costing: {string.Join("; ", costing)}.");
        lines.Add("The decision is yours.");
        var who = new[] { s.EnvRep, s.Field("requested_by") }.Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).Distinct().ToList();
        await D.C.Monday.CommentAsync(s.ScreeningId, string.Join("\n", lines.Where(l => l.Length > 0)), who, ct);
        await D.C.Monday.MoveToLaneAsync(s.ScreeningId, Lanes.Done, ct);
        s.Log("deliver: done");
        await D.C.SharePoint.UploadAsync($"{s.FolderPath}/{ReportComposer.Folder}", "Screening log.json",
            JsonSerializer.SerializeToUtf8Bytes(new { screening = s.ScreeningId, events = s.Events }, new JsonSerializerOptions { WriteIndented = true }), ct);
        var outcome = new ScreeningOutcome(s.ScreeningId, s.Outcome ?? "conditional", s.OutcomeReasons, s.Compliance?.Issue ?? "");
        await ctx.YieldOutputAsync(outcome, ct);
        return outcome;
    }
}
