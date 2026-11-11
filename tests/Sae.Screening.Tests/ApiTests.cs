using System.Text.Json;
using Sae.Screening.Api;
using Sae.Screening.Compliance;
using Sae.Screening.Core.Domain;
using Sae.Screening.Core.Llm;
using Sae.Screening.Workflow;

namespace Sae.Screening.Tests;

public class ApiTests
{
    private static (ScreeningApi Api, InlineQueue Queue) ApiFor(World w)
    {
        var q = new InlineQueue();
        return (new ScreeningApi(w.Runner, w.Fake.AsConnectors(), w.Options, new ComplianceService(w.Fake.AsConnectors(), w.Options, new NoLlm()), q), q);
    }

    private static JsonElement Json(object o) => JsonSerializer.SerializeToElement(o);

    [Theory]
    [InlineData("Okay, go ahead", "exception")]
    [InlineData("I've read the document, please go ahead", "exception")]
    [InlineData("\U0001F44D", "exception")]
    [InlineData(":+1:", "exception")]
    [InlineData("Not compliant", "not_compliant")]
    [InlineData("No, the issue stands", "not_compliant")]
    [InlineData("not okay", "not_compliant")]
    [InlineData("Is this the same company as last year?", null)]
    [InlineData("Thanks, looking into it", null)]
    public void Any_okay_is_enough_a_no_closes_a_question_waits(string text, string? expected) =>
        Assert.Equal(expected, Commands.ParseExco(text));

    [Fact]
    public async Task Monday_challenge_new_item_and_plan_approval_comment()
    {
        using var w = new World();
        var (api, q) = ApiFor(w);
        Assert.Equal("abc", Json(await api.MondayEventAsync(Json(new { challenge = "abc" }))).GetProperty("challenge").GetString());
        await api.MondayEventAsync(Json(new { @event = new { type = "create_pulse", pulseId = 1, boardId = 9 } }));
        await q.DrainAsync();
        Assert.Equal(Waits.PlanApproval, (await w.Runner.StatusAsync(World.Item))!.WaitingFor);
        await api.MondayEventAsync(Json(new { @event = new { type = "create_update", pulseId = 1, textBody = "Approved, go ahead" } }));
        await q.DrainAsync();
        Assert.Equal(Lanes.Done, w.Lane);
    }

    [Fact]
    public async Task Slack_thread_reply_decides_and_only_approvers_count()
    {
        var f = Fixtures.Fields();
        f["company_name"] = "Highveld Brewery";
        using var w = new World(f);
        w.Options.ExcoApproverSlackIds = "U_EXCO";
        var (api, q) = ApiFor(w);
        await w.Runner.StartAsync(World.Item, "b1");
        await w.Runner.ResumeAsync(World.Item, new HumanAnswer(Waits.PlanApproval, true));
        var ts = (await w.Runner.StatusAsync(World.Item))!.Detail;

        var other = await api.SlackEventAsync(Json(new { @event = new { type = "message", channel = "CEXCO", thread_ts = ts, user = "U_X", text = "go ahead", ts = "1700000100.1" } }));
        Assert.Contains("not an approver", Json(other).GetProperty("ignored").GetString());
        await api.SlackEventAsync(Json(new { @event = new { type = "message", channel = "CEXCO", thread_ts = ts, user = "U_EXCO", text = "Go ahead, it is a tenant", ts = "1700000100.2" } }));
        await q.DrainAsync();
        Assert.Equal(Lanes.Done, w.Lane);
        Assert.Contains(w.Fake.Comments, c => c.Body.Contains("by EXCO member") && c.Body.Contains("via slack"));
    }

    [Fact]
    public async Task Exco_poll_resumes_from_the_thread()
    {
        var f = Fixtures.Fields();
        f["company_name"] = "Highveld Brewery";
        using var w = new World(f);
        var (api, _) = ApiFor(w);
        await w.Runner.StartAsync(World.Item, "b1");
        await w.Runner.ResumeAsync(World.Item, new HumanAnswer(Waits.PlanApproval, true));
        var ts = (await w.Runner.StatusAsync(World.Item))!.Detail;
        w.Fake.SlackThreads[ts] = [new(ts, null, "flag", "B1"), new("1700000100.1", "U_EXCO", "Not compliant, funder excludes it")];
        await api.ExcoPollAsync();
        Assert.Equal(Lanes.FinishedNotCompliant, w.Lane);
    }

    [Fact]
    public async Task Monitoring_rechecks_only_opted_in_clients()
    {
        var f = Fixtures.Fields();
        f["monitor_client"] = "yes";
        f["proposal_status"] = "won";
        f["company_name"] = "Big Brewery";
        using var w = new World(f);
        w.Fake.Items["2"] = new("2", "Other", "b1", new Dictionary<string, string>(Fixtures.Fields()) { ["monitor_client"] = "no" });
        var (api, _) = ApiFor(w);
        var r = Json(await api.MonitoringAsync());
        Assert.Equal(["1"], r.GetProperty("checked").EnumerateArray().Select(x => x.GetString()));
        Assert.Contains(w.Fake.SlackLog, m => m.Kind == "flag" && m.Text.StartsWith("*Monitoring*"));
    }
}
