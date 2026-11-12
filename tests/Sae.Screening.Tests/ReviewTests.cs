using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Sae.Screening.Api;
using Sae.Screening.Compliance;
using Sae.Screening.Core.Domain;
using Sae.Screening.Core.Llm;
using Sae.Screening.Core.Ports;
using Sae.Screening.Workflow;
using Sae.Screening.Workflow.Storage;

namespace Sae.Screening.Tests;

/// <summary>Regression tests for the findings of the independent review (12 November 2026).</summary>
public class ReviewTests
{
    private static (ScreeningApi Api, InlineQueue Queue) ApiFor(World w)
    {
        var q = new InlineQueue();
        return (new ScreeningApi(w.Runner, w.Fake.AsConnectors(), w.Options, new ComplianceService(w.Fake.AsConnectors(), w.Options, new NoLlm()), q), q);
    }

    private static JsonElement Json(object o) => JsonSerializer.SerializeToElement(o);

    private static JsonElement Comment(string text, int user = 103) =>
        Json(new { @event = new { type = "create_update", pulseId = 1, userId = user, textBody = text } });

    [Fact] // finding 1: the agent's own comments are never answers, at any wait
    public async Task The_agents_own_comments_are_never_read_as_answers()
    {
        var f = Fixtures.Fields();
        f.Remove("footprint");
        using var w = new World(f);
        var (api, q) = ApiFor(w);
        await w.Runner.StartAsync(World.Item, "b1");
        foreach (var c in w.Fake.Comments.ToList()) await api.MondayEventAsync(Comment(c.Body)); // echo of "please reply updated"
        await q.DrainAsync();
        Assert.Equal(Waits.MissingInfo, (await w.Runner.StatusAsync(World.Item))!.WaitingFor);
        Assert.Single(w.Fake.Comments); // no loop

        w.Fake.Items[World.Item].Fields["footprint"] = "12 ha";
        await api.MondayEventAsync(Comment("updated", 101));
        await q.DrainAsync();
        Assert.Equal(Waits.PlanApproval, (await w.Runner.StatusAsync(World.Item))!.WaitingFor);
        foreach (var c in w.Fake.Comments.ToList()) await api.MondayEventAsync(Comment(c.Body)); // echo of "reply approved"
        await q.DrainAsync();
        Assert.Equal(Waits.PlanApproval, (await w.Runner.StatusAsync(World.Item))!.WaitingFor);
    }

    [Fact] // finding 3: only the environmental rep approves the plan
    public async Task Only_the_environmental_rep_approves_the_plan()
    {
        using var w = new World();
        var (api, q) = ApiFor(w);
        await w.Runner.StartAsync(World.Item, "b1");
        var r = Json(await api.MondayEventAsync(Comment("Approved", user: 999)));
        await q.DrainAsync();
        Assert.Contains("may not answer", r.GetProperty("ignored").GetString());
        Assert.Equal(Waits.PlanApproval, (await w.Runner.StatusAsync(World.Item))!.WaitingFor);
    }

    [Fact] // finding 4: an EXCO decision on Monday only from the named approvers (Rethabile)
    public async Task Exco_on_monday_only_from_the_named_approvers()
    {
        var f = Fixtures.Fields();
        f["company_name"] = "Highveld Brewery";
        using var w = new World(f);
        var (api, q) = ApiFor(w);
        await w.Runner.StartAsync(World.Item, "b1");
        await w.Runner.ResumeAsync(World.Item, new HumanAnswer(Waits.PlanApproval, true));
        await api.MondayEventAsync(Comment("ok", user: 424242));
        await q.DrainAsync();
        Assert.Equal(Waits.XcoDecision, (await w.Runner.StatusAsync(World.Item))!.WaitingFor);
        await api.MondayEventAsync(Comment("ok, go ahead", user: 555));
        await q.DrainAsync();
        Assert.Equal(Lanes.Done, w.Lane);
    }

    [Fact] // finding 5: the Cosmos document keeps the checkpoint content
    public void Cosmos_checkpoint_documents_keep_their_content()
    {
        var value = JsonDocument.Parse("""{"state":{"screening":"1","events":["a"]},"n":3}""").RootElement;
        var doc = CosmosCheckpointStore.ToDoc("1", "cp1", null, value);
        var newtonsoft = Newtonsoft.Json.JsonConvert.SerializeObject(doc); // the Cosmos SDK default serializer
        var back = Newtonsoft.Json.JsonConvert.DeserializeObject<CosmosCheckpointStore.Doc>(newtonsoft)!;
        Assert.Equal(3, CosmosCheckpointStore.FromDoc(back).GetProperty("n").GetInt32());
        Assert.Equal("1:cp1", back.id);
    }

    [Fact] // finding 6, R-152: a failure is reported on the item and a retry continues without asking again
    public async Task A_failed_step_is_reported_and_a_retry_continues_from_the_checkpoint()
    {
        using var w = new World();
        await w.Runner.StartAsync(World.Item, "b1");
        w.Fake.FailUploadsContaining = "02 Spatial";
        var r = await w.Runner.ResumeAsync(World.Item, new HumanAnswer(Waits.PlanApproval, true));
        Assert.NotNull(r.Error);
        var status = await w.Runner.StatusAsync(World.Item);
        Assert.StartsWith("delegate:", status!.Error);
        Assert.DoesNotContain("   at ", status.Error); // no stack trace
        Assert.Contains(w.Fake.Comments, c => c.Body.Contains("The screening stopped at step delegate"));
        Assert.True((await w.Runner.StartAsync(World.Item, "b1")).Ignored); // a second start does not begin again

        w.Fake.FailUploadsContaining = null;
        r = await w.Runner.RetryAsync(World.Item);
        Assert.True(r.Finished);
        Assert.Equal(Lanes.Done, w.Lane);
        Assert.Single(w.Fake.Comments, c => c.Body.Contains("ready for your review")); // the plan was not asked again
        Assert.DoesNotContain(w.Fake.Files.Keys, k => k.EndsWith("Screening plan v2.docx"));
    }

    [Fact] // finding 6, R-078: an unreadable DFFE report does not stop the screening
    public async Task An_unreadable_dffe_report_does_not_stop_the_screening()
    {
        using var w = new World();
        await w.Runner.StartAsync(World.Item, "b1");
        w.Fake.Files["Environmental Screenings/Test Farm SAE-0001/03 DFFE/dffe.pdf"] = Encoding.UTF8.GetBytes("not a pdf");
        var r = await w.Runner.ResumeAsync(World.Item, new HumanAnswer(Waits.PlanApproval, true));
        Assert.True(r.Finished);
        Assert.Equal(Lanes.Done, w.Lane);
    }

    [Fact] // R-015, R-016: the screening waits until a person assigns the environmental rep
    public async Task The_screening_waits_for_the_assignment_in_the_daily_huddle()
    {
        var f = Fixtures.Fields();
        f.Remove("env_rep");
        using var w = new World(f);
        var (api, q) = ApiFor(w);
        var r = await w.Runner.StartAsync(World.Item, "b1");
        Assert.Equal(Waits.Assignment, r.WaitingFor);
        Assert.DoesNotContain(w.Fake.Files.Keys, k => k.Contains("Screening plan")); // nothing provisioned yet

        await api.MondayEventAsync(Json(new { @event = new { type = "change_column_value", pulseId = 1, columnId = "status" } }));
        await q.DrainAsync();
        Assert.Equal(Waits.Assignment, (await w.Runner.StatusAsync(World.Item))!.WaitingFor);

        w.Fake.Items[World.Item].Fields["env_rep"] = "103";
        await api.MondayEventAsync(Json(new { @event = new { type = "change_column_value", pulseId = 1, columnId = "env_rep", userId = 7 } }));
        await q.DrainAsync();
        Assert.Equal(Waits.PlanApproval, (await w.Runner.StatusAsync(World.Item))!.WaitingFor);
        Assert.Contains(w.Fake.Comments, c => c.Body.Contains("Screening started") && c.Mentions.Contains("103")); // R-023
    }

    [Fact] // R-107, R-111, R-132: the result and the log next to the report; the requester gets the summary
    public async Task The_result_the_log_and_the_requester_summary()
    {
        var f = Fixtures.Fields();
        f["requested_by"] = "201";
        using var w = new World(f);
        await w.Runner.StartAsync(World.Item, "b1");
        await w.Runner.ResumeAsync(World.Item, new HumanAnswer(Waits.PlanApproval, true));
        var result = JsonDocument.Parse(w.Fake.Files.First(k => k.Key.EndsWith("05 Report/Screening result.json")).Value).RootElement;
        Assert.Equal("conditional", result.GetProperty("outcome").GetString());
        var log = JsonDocument.Parse(w.Fake.Files.First(k => k.Key.EndsWith("05 Report/Screening log.json")).Value).RootElement;
        Assert.Contains(log.GetProperty("events").EnumerateArray(), e => e.GetString()!.EndsWith("deliver: done"));
        Assert.Contains(w.Fake.Comments.Last().Mentions, m => m == "201");
    }

    [Fact] // finding 11: monitoring keeps the screening's record, asks SearchWorks again, and raises a concern once
    public async Task Monitoring_keeps_the_record_and_raises_a_concern_once()
    {
        var f = Fixtures.Fields();
        f["company_name"] = "Highveld Brewery";
        f["monitor_client"] = "yes";
        f["proposal_status"] = "open";
        using var w = new World(f);
        var (api, _) = ApiFor(w);
        await w.Runner.StartAsync(World.Item, "b1");
        Assert.Empty(JsonSerializer.SerializeToElement(await api.MonitoringAsync()).GetProperty("checked").EnumerateArray()); // active: skipped

        await w.Runner.ResumeAsync(World.Item, new HumanAnswer(Waits.PlanApproval, true));
        await w.Runner.ResumeAsync(World.Item, new HumanAnswer(Waits.XcoDecision, Decision: "exception", By: "EXCO member", Channel: "slack"));
        var original = w.Fake.Files.First(k => k.Key.EndsWith("04 Compliance/Compliance and KYC check.docx")).Value;

        await api.MonitoringAsync();
        await api.MonitoringAsync();
        Assert.Equal(original, w.Fake.Files.First(k => k.Key.EndsWith("04 Compliance/Compliance and KYC check.docx")).Value);
        Assert.Contains(w.Fake.Files.Keys, k => k.Contains("(monitoring "));
        Assert.Equal(0, w.Fake.Comments.Count(c => c.Body.Contains("Monitoring"))); // the issue EXCO already decided is not new
    }

    [Fact] // finding 18: one broken thread does not stop the poll for the others
    public async Task A_broken_thread_does_not_stop_the_poll()
    {
        var f = Fixtures.Fields();
        f["company_name"] = "Highveld Brewery";
        using var w = new World(f);
        var (api, _) = ApiFor(w);
        await w.Runner.StartAsync(World.Item, "b1");
        await w.Runner.ResumeAsync(World.Item, new HumanAnswer(Waits.PlanApproval, true));
        var ts = (await w.Runner.StatusAsync(World.Item))!.Detail;
        await w.Runner.Index.SetAsync(new ScreeningStatus("2", Waits.XcoDecision, "999.1", false, null, DateTimeOffset.UtcNow));
        w.Fake.BrokenThreads.Add("999.1");
        w.Fake.SlackThreads[ts] = [new(ts, null, "flag", "B1"), new("1700000100.1", "U_EXCO", "Not compliant")];
        var r = JsonSerializer.SerializeToElement(await api.ExcoPollAsync());
        Assert.Equal(["2"], r.GetProperty("failed").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(Lanes.FinishedNotCompliant, w.Lane);
    }

    [Fact] // R-010: a screening that waits too long is raised on the item
    public async Task A_screening_that_waits_too_long_is_raised()
    {
        using var w = new World();
        var (api, _) = ApiFor(w);
        await w.Runner.StartAsync(World.Item, "b1");
        var s = (await w.Runner.StatusAsync(World.Item))!;
        await w.Runner.Index.SetAsync(s with { WaitingSince = DateTimeOffset.UtcNow.AddDays(-9) });
        await api.StaleAsync();
        Assert.Contains(w.Fake.Comments, c => c.Body.Contains("waited 9 days for plan approval") && c.Mentions.Contains("103"));
    }

    [Fact] // finding 9: a cancellation-type error in one job does not stop the queue
    public async Task The_background_queue_survives_a_failing_job()
    {
        var queue = new BackgroundQueue(NullLogger<BackgroundQueue>.Instance);
        using var cts = new CancellationTokenSource();
        await queue.StartAsync(cts.Token);
        var done = new TaskCompletionSource();
        queue.Enqueue(_ => throw new TaskCanceledException("HttpClient timeout"));
        queue.Enqueue(_ => { done.SetResult(); return Task.CompletedTask; });
        Assert.Same(done.Task, await Task.WhenAny(done.Task, Task.Delay(5000)));
        await queue.StopAsync(CancellationToken.None);
    }

    [Theory] // finding 13: no ".." and no path separators in names
    [InlineData("Knowledge/../HR/salaries.txt", false)]
    [InlineData("Environmental Screenings/Farm 1/04 Compliance/x.docx", true)]
    [InlineData("a//b", false)]
    public void Sharepoint_paths_are_checked(string path, bool safe) => Assert.Equal(safe, SharePointPaths.IsSafe(path));

    [Fact]
    public void Sharepoint_names_cannot_climb_out()
    {
        var name = SharePointPaths.SafeName("../../Other Site SAE-9/05 Report/x.docx");
        Assert.DoesNotContain("/", name);
        Assert.True(SharePointPaths.IsSafe($"Environmental Screenings/Test Farm SAE-0001/01 Request/{name}"));
        Assert.Equal("Portion 12-3 SAE-9", SharePointPaths.SafeName("Portion 12/3 SAE-9"));
    }
}

/// <summary>The webhooks over real HTTP, with the production wiring (finding 10, 16, 17 and the auth paths).</summary>
public class HttpAuthTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _http;

    public HttpAuthTests(WebApplicationFactory<Program> factory)
    {
        Environment.SetEnvironmentVariable("JOBS_TOKEN", "t0ken");
        Environment.SetEnvironmentVariable("SLACK_SIGNING_SECRET", "s3cret");
        Environment.SetEnvironmentVariable("MONDAY_SIGNING_SECRET", null);
        Environment.SetEnvironmentVariable("Screening__CheckpointPath", Path.Combine(Path.GetTempPath(), "sae-http-" + Guid.NewGuid().ToString("N")));
        _http = factory.WithWebHostBuilder(b => b.UseSetting("Screening:ConnectorsMode", "real")).CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private static StringContent Body(string json) => new(json, Encoding.UTF8, "application/json");

    [Fact]
    public async Task Monday_without_a_signing_secret_is_refused_but_the_challenge_works()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.PostAsync("/webhooks/monday", Body("""{"event":{"type":"create_pulse","pulseId":1}}"""))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _http.PostAsync("/webhooks/monday", Body("""{"challenge":"x"}"""))).StatusCode);
    }

    [Fact]
    public async Task Slack_with_a_bad_signature_is_refused() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/webhooks/slack")
        {
            Content = Body("""{"type":"url_verification","challenge":"x"}"""),
            Headers = { { "X-Slack-Request-Timestamp", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString() }, { "X-Slack-Signature", "v0=bad" } },
        })).StatusCode);

    [Theory]
    [InlineData("/jobs/monitoring", "POST")]
    [InlineData("/jobs/exco-poll", "POST")]
    [InlineData("/jobs/stale", "POST")]
    [InlineData("/jobs/retry/1", "POST")]
    [InlineData("/screenings/1", "GET")]
    public async Task Jobs_and_status_need_the_token(string path, string method)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.SendAsync(new HttpRequestMessage(new HttpMethod(method), path))).StatusCode);
        var wrong = new HttpRequestMessage(new HttpMethod(method), path) { Headers = { { "Authorization", "Bearer nope" } } };
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.SendAsync(wrong)).StatusCode);
    }

    [Fact]
    public async Task Status_with_the_token_answers()
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/screenings/42") { Headers = { { "Authorization", "Bearer t0ken" } } };
        Assert.Equal(HttpStatusCode.NotFound, (await _http.SendAsync(req)).StatusCode);
    }

    [Fact]
    public async Task Oauth_callback_without_the_matching_state_is_refused()
    {
        var r = await _http.GetAsync("/oauth/monday/callback?code=abc&state=forged");
        Assert.True(r.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotImplemented);
    }
}
