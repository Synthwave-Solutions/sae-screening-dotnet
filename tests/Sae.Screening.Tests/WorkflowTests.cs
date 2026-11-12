using DocumentFormat.OpenXml.Packaging;
using Sae.Screening.Core.Domain;
using Sae.Screening.Workflow;

namespace Sae.Screening.Tests;

public class WorkflowTests
{
    private static HumanAnswer Approve() => new(Waits.PlanApproval, Approved: true);

    [Fact]
    public async Task Happy_path_waits_for_the_plan_then_runs_to_done()
    {
        using var w = new World();
        var r = await w.Runner.StartAsync(World.Item, "b1");
        Assert.Equal(Waits.PlanApproval, r.WaitingFor);
        Assert.Equal(Lanes.PlanForApproval, w.Lane);
        Assert.Contains(w.Fake.Files.Keys, k => k.EndsWith("Screening plan v1.docx"));
        Assert.EndsWith("Test Farm SAE-0001", w.Fake.Links[World.Item]["screening_folder"].Url);
        Assert.Contains(w.Fake.Files.Keys, k => k.EndsWith("01 Request/test-farm.kml"));

        r = await w.Restarted().ResumeAsync(World.Item, Approve()); // resumes from the checkpoint, as after a restart
        Assert.True(r.Finished);
        Assert.Equal(Lanes.Done, w.Lane);
        Assert.Contains(w.Fake.Files.Keys, k => k.EndsWith("04 Compliance/Compliance and KYC check.docx"));
        Assert.Contains(w.Fake.Files.Keys, k => k.EndsWith("02 Spatial/Spatial findings.docx"));
        Assert.Contains(w.Fake.Files.Keys, k => k.EndsWith("05 Report/Screening report (draft).docx"));
        Assert.Contains("The decision is yours", w.Fake.Comments.Last().Body);
        Assert.Contains(w.Fake.Comments, c => c.Body.Contains("Compliance and KYC check done: CLEAR"));
        Assert.Equal("conditional", (await w.Runner.StatusAsync(World.Item))!.Outcome); // spatial has not run: a human must look
        Assert.Contains(w.Audit.Records, a => a.Step == "compliance_first" && a.Status == "ok");
        Assert.Contains(w.Audit.Records, a => a.Step == "request_approval" && a.Status == "waiting_for_human");
    }

    [Fact]
    public async Task Changes_requested_write_a_new_plan_version()
    {
        using var w = new World();
        await w.Runner.StartAsync(World.Item, "b1");
        var r = await w.Runner.ResumeAsync(World.Item, new HumanAnswer(Waits.PlanApproval, false, "add the servitudes"));
        Assert.Equal(Waits.PlanApproval, r.WaitingFor);
        Assert.Contains(w.Fake.Files.Keys, k => k.EndsWith("Screening plan v2.docx"));
    }

    [Fact]
    public async Task Missing_information_asks_the_reps_and_waits()
    {
        var fields = Fixtures.Fields();
        fields.Remove("company_registration");
        using var w = new World(fields);
        var r = await w.Runner.StartAsync(World.Item, "b1");
        Assert.Equal(Waits.MissingInfo, r.WaitingFor);
        Assert.Equal(Lanes.MissingInformation, w.Lane);
        Assert.Contains("company_registration", w.Fake.Comments[0].Body);
        Assert.Equal(["101", "103"], w.Fake.Comments[0].Mentions.OrderBy(x => x)); // R-009: KYC data from sales; the env rep informed
        Assert.Contains("From sales: company_registration", w.Fake.Comments[0].Body);

        w.Fake.Items[World.Item].Fields["company_registration"] = "2020/000001/07";
        r = await w.Runner.ResumeAsync(World.Item, new HumanAnswer(Waits.MissingInfo));
        Assert.Equal(Waits.PlanApproval, r.WaitingFor);
    }

    [Fact]
    public async Task A_point_instead_of_a_polygon_is_missing_information()
    {
        using var w = new World(siteFile: Fixtures.PointKml);
        var r = await w.Runner.StartAsync(World.Item, "b1");
        Assert.Equal(Waits.MissingInfo, r.WaitingFor);
        Assert.Contains("polygon", w.Fake.Comments[0].Body);
    }

    private static async Task<World> Flagged()
    {
        var f = Fixtures.Fields();
        f["company_name"] = "Highveld Brewery";
        f["activity"] = "large brewery";
        var w = new World(f);
        await w.Runner.StartAsync(World.Item, "b1");
        var r = await w.Runner.ResumeAsync(World.Item, Approve());
        Assert.Equal(Waits.XcoDecision, r.WaitingFor);
        return w;
    }

    [Fact]
    public async Task A_flag_goes_to_monday_and_the_exco_channel_with_the_document()
    {
        using var w = await Flagged();
        Assert.Equal(Lanes.Flagged, w.Lane);
        var note = w.Fake.Comments.First(c => c.Body.Contains("FLAG"));
        Assert.Equal(["555"], note.Mentions);
        var post = w.Fake.SlackLog.First(m => m.Kind == "flag");
        Assert.Contains("PPA", post.Text);
        Assert.Contains("packhouse", post.Text);
        Assert.Contains(w.Fake.SlackLog, m => m.Kind == "file" && m.Text == "Compliance and KYC check.docx");
        Assert.Equal(post.Ts, (await w.Runner.StatusAsync(World.Item))!.Detail); // the thread to read
        Assert.DoesNotContain(w.Fake.Files.Keys, k => k.Contains("05 Report")); // nothing ran past the flag
    }

    [Fact]
    public async Task Exco_not_compliant_closes_the_item()
    {
        using var w = await Flagged();
        var r = await w.Restarted().ResumeAsync(World.Item, new HumanAnswer(Waits.XcoDecision, Decision: "not_compliant",
            By: "EXCO member", Grounds: "funder excludes it", Channel: "slack"));
        Assert.True(r.Finished);
        Assert.Equal(Lanes.FinishedNotCompliant, w.Lane);
        Assert.Equal("not_compliant", (await w.Runner.StatusAsync(World.Item))!.Outcome);
        Assert.Contains(w.Fake.SlackLog, m => m.Kind == "reply" && m.Text.Contains("closed"));
    }

    [Fact]
    public async Task Exco_okay_is_logged_with_grounds_and_the_run_continues()
    {
        using var w = await Flagged();
        await w.Runner.ResumeAsync(World.Item, new HumanAnswer(Waits.XcoDecision, Decision: "exception", By: "EXCO member",
            At: "2026-11-10T15:00", Grounds: "Go ahead: the brewery is a tenant, not the client", Channel: "slack"));
        Assert.Equal(Lanes.Done, w.Lane);
        var log = w.Fake.Comments.First(c => c.Body.Contains("EXCO decision")).Body;
        Assert.Contains("exception granted, by EXCO member", log);
        Assert.Contains("tenant, not the client", log);
        var doc = w.Fake.Files.First(k => k.Key.EndsWith("Compliance and KYC check.docx")).Value;
        using var word = WordprocessingDocument.Open(new MemoryStream(doc), false);
        Assert.Contains("EXCO member", word.MainDocumentPart!.Document!.Body!.InnerText);
    }

    [Fact]
    public async Task Slack_down_falls_back_to_monday()
    {
        var f = Fixtures.Fields();
        f["company_name"] = "Highveld Brewery";
        using var w = new World(f);
        w.Fake.SlackDown = true;
        await w.Runner.StartAsync(World.Item, "b1");
        var r = await w.Runner.ResumeAsync(World.Item, Approve());
        Assert.Equal(Waits.XcoDecision, r.WaitingFor);
        Assert.Contains(w.Fake.Comments, c => c.Body.Contains("Could not post in the EXCO Slack channel"));
    }

    [Fact]
    public async Task An_answer_of_the_wrong_kind_is_ignored()
    {
        using var w = new World();
        await w.Runner.StartAsync(World.Item, "b1");
        var r = await w.Runner.ResumeAsync(World.Item, new HumanAnswer(Waits.XcoDecision, Decision: "exception"));
        Assert.True(r.Ignored);
        Assert.Equal(Waits.PlanApproval, (await w.Runner.StatusAsync(World.Item))!.WaitingFor);
    }
}
