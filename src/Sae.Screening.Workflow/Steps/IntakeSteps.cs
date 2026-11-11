using Microsoft.Agents.AI.Workflows;
using Sae.Screening.Core.Domain;
using Sae.Screening.Spatial;

namespace Sae.Screening.Workflow.Steps;

/// <summary>A new item on the board starts a screening.</summary>
public sealed class Begin(Deps d) : StepExecutor<StartScreening, Step>("begin", d)
{
    protected override ValueTask<Step> RunAsync(StartScreening start, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        s.ScreeningId = start.ItemId;
        s.BoardId = start.BoardId;
        s.Log("begin");
        return ValueTask.FromResult(new Step("intake"));
    }
}

/// <summary>US-3: required fields per type, a polygon of the site, its area in the metric projection.</summary>
public sealed class Intake(Deps d) : StepExecutor<Step, Step>("intake_check", d)
{
    protected override async ValueTask<Step> RunAsync(Step _, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        var item = await D.C.Monday.GetItemAsync(s.ScreeningId, ct);
        s.Fields = item.Fields;
        var file = await D.C.Monday.GetItemFileAsync(s.ScreeningId, "spatial_data", ct);
        var r = IntakeTriage.Check(s.Fields, file);
        s.Missing = [.. r.Missing];
        if (r.Problem is { } p) s.Missing.Add(p);
        s.SiteWkt = r.SiteWkt;
        s.SiteAreaHa = r.AreaHa;
        s.SiteCrs = r.Crs;
        s.Log(s.Missing.Count > 0 ? $"intake_check: missing {string.Join(", ", s.Missing)}" : "intake_check: complete");
        return new Step(s.Missing.Count > 0 ? "missing" : "complete");
    }
}

/// <summary>Missing information goes back to the sales and engineering reps, by name.</summary>
public sealed class RequestInfo(Deps d) : StepExecutor<Step, HumanAsk>("request_info", d)
{
    protected override async ValueTask<HumanAsk> RunAsync(Step _, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        await D.C.Monday.MoveToLaneAsync(s.ScreeningId, Lanes.MissingInformation, ct);
        var reps = new[] { s.Field("sales_rep"), s.Field("engineering_rep") }.Where(x => x.Length > 0).ToList();
        await D.C.Monday.CommentAsync(s.ScreeningId,
            $"Before the screening can start, this request needs: {string.Join("; ", s.Missing)}. " +
            "Please update the item and reply 'updated'.", reps, ct);
        s.Log("request_info: reps asked");
        return new HumanAsk(Waits.MissingInfo, s.ScreeningId, string.Join("; ", s.Missing));
    }
}

public sealed class InfoReceived(Deps d) : StepExecutor<HumanAnswer, Step>("info_received", d)
{
    protected override ValueTask<Step> RunAsync(HumanAnswer a, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        s.Log("missing_info: answered");
        return ValueTask.FromResult(new Step("recheck"));
    }
}

/// <summary>The environmental rep is assigned in the daily huddle; the field on the item is read here.</summary>
public sealed class Assign(Deps d) : StepExecutor<Step, Step>("assign", d)
{
    protected override ValueTask<Step> RunAsync(Step _, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        s.EnvRep = s.Field("env_rep") is { Length: > 0 } rep ? rep : null;
        s.Log($"assign: {s.EnvRep ?? "no rep yet"}");
        return ValueTask.FromResult(new Step("provision"));
    }
}

/// <summary>US-5, US-9: the SharePoint folder (site name plus site id), the request file in 01 Request, the link.</summary>
public sealed class Provision(Deps d) : StepExecutor<Step, Step>("provision", d)
{
    protected override async ValueTask<Step> RunAsync(Step _, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        var (path, url) = await D.C.SharePoint.CreateScreeningFolderAsync(s.Field("site_name"), s.Field("site_id"), ct);
        s.FolderPath = path;
        s.FolderUrl = url;
        if (await D.C.Monday.GetItemFileAsync(s.ScreeningId, "spatial_data", ct) is { } f)
            await D.C.SharePoint.UploadAsync($"{path}/01 Request", f.Name, f.Content, ct);
        await D.C.Monday.SetLinkAsync(s.ScreeningId, "screening_folder", url, "Screening folder", ct);
        await D.C.Monday.MoveToLaneAsync(s.ScreeningId, Lanes.PlanForApproval, ct);
        s.Log("provision: folder created");
        return new Step("plan");
    }
}
