using Microsoft.Agents.AI.Workflows;
using Sae.Screening.Core.Domain;
using Sae.Screening.Core.Ports;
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

/// <summary>US-3, R-006, R-007: required fields, a site file that can be screened (a polygon; a point for a rooftop), its area.</summary>
public sealed class Intake(Deps d) : StepExecutor<Step, Step>("intake_check", d)
{
    protected override async ValueTask<Step> RunAsync(Step _, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        var item = await D.C.Monday.GetItemAsync(s.ScreeningId, ct);
        s.Fields = item.Fields;
        var file = await D.C.Monday.GetItemFileAsync(s.ScreeningId, "spatial_data", ct);
        var r = IntakeTriage.Check(s.Fields, file);
        s.Missing = [.. r.Missing];
        if (r.Problem is { } p && !s.Missing.Contains(p)) s.Missing.Add(p);
        s.SiteWkt = r.SiteWkt;
        s.SiteAreaHa = r.AreaHa;
        s.SiteCrs = r.Crs;
        s.Log(s.Missing.Count > 0 ? $"intake_check: missing {string.Join(", ", s.Missing)}" : "intake_check: complete");
        return new Step(s.Missing.Count > 0 ? "missing" : "complete");
    }
}

/// <summary>
/// R-008, R-009: company and KYC data are asked from the sales rep, the rest from the engineering rep; the
/// environmental rep is kept informed when assigned. Repeats until complete.
/// </summary>
public sealed class RequestInfo(Deps d) : StepExecutor<Step, HumanAsk>("request_info", d)
{
    protected override async ValueTask<HumanAsk> RunAsync(Step _, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        await D.C.Monday.MoveToLaneAsync(s.ScreeningId, Lanes.MissingInformation, ct);
        var askSales = IntakeRequirements.Load().AskSales.ToHashSet();
        var forSales = s.Missing.Where(m => askSales.Contains(m.Split(' ')[0])).ToList();
        var forEng = s.Missing.Except(forSales).ToList();
        var mentions = new List<string>();
        if (forSales.Count > 0 && s.Field("sales_rep") is { Length: > 0 } sales) mentions.Add(sales);
        if (forEng.Count > 0 && s.Field("engineering_rep") is { Length: > 0 } eng) mentions.Add(eng);
        if (s.Field("env_rep") is { Length: > 0 } env) mentions.Add(env);
        var lines = new List<string>();
        if (forSales.Count > 0) lines.Add($"From sales: {string.Join("; ", forSales)}.");
        if (forEng.Count > 0) lines.Add($"From engineering: {string.Join("; ", forEng)}.");
        await D.C.Monday.CommentAsync(s.ScreeningId,
            "Before the screening can start, this request needs more information. " + string.Join(" ", lines) +
            " Update the item, then reply with a comment that it is updated.", mentions.Distinct().ToList(), ct);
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

/// <summary>
/// R-015, R-016: the environmental rep is assigned by a person in the daily huddle, never by the agent. Until the
/// rep is on the item the screening waits; the assignment starts the folder and the plan.
/// </summary>
public sealed class Assign(Deps d) : StepExecutor<Step, Step>("assign", d)
{
    protected override async ValueTask<Step> RunAsync(Step step, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        if (step.Route == "assigned") s.Fields = (await D.C.Monday.GetItemAsync(s.ScreeningId, ct)).Fields;
        s.EnvRep = s.Field("env_rep") is { Length: > 0 } rep ? rep : null;
        s.Log($"assign: {s.EnvRep ?? "waiting for the daily huddle"}");
        return new Step(s.EnvRep is null ? "unassigned" : "assigned_ok");
    }
}

public sealed class AwaitAssignment(Deps d) : StepExecutor<Step, HumanAsk>("await_assignment", d)
{
    protected override async ValueTask<HumanAsk> RunAsync(Step _, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        await D.C.Monday.MoveToLaneAsync(s.ScreeningId, Lanes.New, ct);
        await D.C.Monday.CommentAsync(s.ScreeningId, "The request is complete. It starts as soon as an environmental rep is assigned on the item.", null, ct);
        return new HumanAsk(Waits.Assignment, s.ScreeningId);
    }
}

public sealed class AssignmentReceived(Deps d) : StepExecutor<HumanAnswer, Step>("assignment_received", d)
{
    protected override ValueTask<Step> RunAsync(HumanAnswer a, ScreeningState s, IWorkflowContext ctx, CancellationToken ct) =>
        ValueTask.FromResult(new Step("assigned"));
}

/// <summary>R-020 to R-023: the folder (site name plus site id), the request file and the screening form in it, the link, the rep told.</summary>
public sealed class Provision(Deps d) : StepExecutor<Step, Step>("provision", d)
{
    protected override async ValueTask<Step> RunAsync(Step _, ScreeningState s, IWorkflowContext ctx, CancellationToken ct)
    {
        var (path, url) = await D.C.SharePoint.CreateScreeningFolderAsync(s.Field("site_name"), s.Field("site_id"), ct);
        s.FolderPath = path;
        s.FolderUrl = url;
        if (await D.C.Monday.GetItemFileAsync(s.ScreeningId, "spatial_data", ct) is { } f)
            await D.C.SharePoint.UploadAsync($"{path}/01 Request", SharePointPaths.SafeName(f.Name), f.Content, ct);
        var form = s.Field("screening_type") == "rooftop" ? D.Options.ScreeningFormRooftopPath : D.Options.ScreeningFormGroundMountPath;
        if (form.Length > 0)
        {
            var slash = form.LastIndexOf('/');
            var (dir, name) = slash < 0 ? ("", form) : (form[..slash], form[(slash + 1)..]);
            await D.C.SharePoint.UploadAsync(path, name, await D.C.SharePoint.ReadAsync(dir, name, ct), ct);
        }
        await D.C.Monday.SetLinkAsync(s.ScreeningId, "screening_folder", url, "Screening folder", ct);
        await D.C.Monday.MoveToLaneAsync(s.ScreeningId, Lanes.PlanForApproval, ct);
        await D.C.Monday.CommentAsync(s.ScreeningId, $"Screening started. The folder is ready: {url}. The plan follows shortly.",
            s.EnvRep is { } rep ? [rep] : [], ct);
        s.Log("provision: folder created");
        return new Step("plan");
    }
}
