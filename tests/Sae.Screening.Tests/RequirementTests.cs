using System.Text;
using Sae.Screening.Core.Domain;
using Sae.Screening.Core.Ports;
using Sae.Screening.Workflow;

namespace Sae.Screening.Tests;

/// <summary>
/// Requirements from the sessions that span several steps (see docs/traceability.md). Each test names the
/// requirement it covers.
/// </summary>
public class RequirementTests
{
    private static HumanAnswer Approve() => new(Waits.PlanApproval, Approved: true);

    [Fact] // R: rooftop does not trigger DFFE (session 2); the report says so
    public async Task Rooftop_skips_dffe()
    {
        var f = Fixtures.Fields();
        f["screening_type"] = "rooftop";
        using var w = new World(f);
        await w.Runner.StartAsync(World.Item, "b1");
        await w.Runner.ResumeAsync(World.Item, Approve());
        var report = Core.Documents.TextExtract.ToText(w.Fake.Files.First(k => k.Key.EndsWith("Screening report (draft).docx")).Value, "r.docx");
        Assert.Contains("Not triggered: rooftop screening", report);
    }

    [Fact] // R: the agent prepares, the rep decides: the outcome is a proposal, never no-go (technical plan section 1)
    public async Task The_report_never_proposes_no_go()
    {
        using var w = new World();
        await w.Runner.StartAsync(World.Item, "b1");
        await w.Runner.ResumeAsync(World.Item, Approve());
        Assert.Contains((await w.Runner.StatusAsync(World.Item))!.Outcome, new[] { "go", "conditional" });
        Assert.DoesNotContain(w.Fake.Comments, c => c.Body.Contains("no-go", StringComparison.OrdinalIgnoreCase));
    }

    [Fact] // R: KYC details stop with the compliance agent (ADR-41) and personal data never leaves the document (ADR-40)
    public async Task Kyc_details_and_id_numbers_stay_in_the_check_document()
    {
        var f = Fixtures.Fields();
        f["private_individual"] = "yes";
        using var w = new World(f);
        w.Fake.SearchWorksResults["company_report:2020/000001/07"] = new NamedFile("SearchWorks report.txt",
            Encoding.UTF8.GetBytes("Example Agri: director ID 8001015009087, sanctions listing found on the OFAC list"));
        await w.Runner.StartAsync(World.Item, "b1");
        var r = await w.Runner.ResumeAsync(World.Item, Approve());
        Assert.Equal(Waits.XcoDecision, r.WaitingFor); // the sanctions hit is a flag

        var outbound = w.Fake.Comments.Select(c => c.Body).Concat(w.Fake.SlackLog.Select(m => m.Text)).ToList();
        Assert.DoesNotContain(outbound, t => t.Contains("8001015009087"));
        var files = w.Dir.GetFiles("*json", SearchOption.AllDirectories); // checkpoints are named "...%2Ejson"
        Assert.True(files.Length > 2); // checkpoints and the status were written
        var checkpoints = string.Concat(files.Select(x =>
        {
            using var fs = new FileStream(x.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return new StreamReader(fs).ReadToEnd();
        }));
        Assert.DoesNotContain("8001015009087", checkpoints);
        Assert.DoesNotContain("OFAC list", checkpoints); // the finding text is not in the workflow state
        var doc = Core.Documents.TextExtract.ToText(w.Fake.Files.First(k => k.Key.EndsWith("Compliance and KYC check.docx")).Value, "c.docx");
        Assert.Contains("sanctions", doc);
    }

    [Fact] // R: no online research on a private individual (POPIA, session 3)
    public async Task A_private_individual_is_not_searched_online()
    {
        var f = Fixtures.Fields();
        f["private_individual"] = "yes";
        using var w = new World(f, llm: new CountingLlm());
        await w.Runner.StartAsync(World.Item, "b1");
        await w.Runner.ResumeAsync(World.Item, Approve());
        Assert.Equal(0, CountingLlm.ToolRuns);
    }

    [Fact] // R: one decision per flag, even when a Slack event and the polling job arrive together
    public async Task Two_answers_at_once_resume_only_once()
    {
        var f = Fixtures.Fields();
        f["company_name"] = "Highveld Brewery";
        using var w = new World(f);
        await w.Runner.StartAsync(World.Item, "b1");
        await w.Runner.ResumeAsync(World.Item, Approve());
        var a = new HumanAnswer(Waits.XcoDecision, Decision: "exception", By: "EXCO member", Channel: "slack");
        var results = await Task.WhenAll(w.Runner.ResumeAsync(World.Item, a), w.Runner.ResumeAsync(World.Item, a));
        Assert.Single(results, x => !x.Ignored);
        Assert.Single(w.Fake.Comments, c => c.Body.Contains("EXCO decision"));
        Assert.Equal(Lanes.Done, w.Lane);
    }

    [Fact] // R: still missing after "updated": the reps are asked again, the screening does not start
    public async Task Still_missing_information_asks_again()
    {
        var f = Fixtures.Fields();
        f.Remove("footprint");
        using var w = new World(f);
        await w.Runner.StartAsync(World.Item, "b1");
        var r = await w.Runner.ResumeAsync(World.Item, new HumanAnswer(Waits.MissingInfo));
        Assert.Equal(Waits.MissingInfo, r.WaitingFor);
        Assert.Equal(2, w.Fake.Comments.Count(c => c.Body.Contains("footprint")));
    }

    [Fact] // R: every step is logged with the screening id (technical plan section 5, ADR-09)
    public async Task Every_step_writes_an_audit_record()
    {
        using var w = new World();
        await w.Runner.StartAsync(World.Item, "b1");
        await w.Runner.ResumeAsync(World.Item, Approve());
        var steps = w.Audit.Records.Select(a => a.Step).ToHashSet();
        foreach (var s in new[] { "begin", "intake_check", "assign", "provision", "plan", "request_approval", "plan_decision",
                                  "compliance_first", "delegate", "compose", "deliver" })
            Assert.Contains(s, steps);
        Assert.All(w.Audit.Records, a => Assert.Equal(World.Item, a.ScreeningId));
    }

    [Fact] // R: a new item does not restart a screening that is already running
    public async Task Starting_twice_does_not_duplicate()
    {
        using var w = new World();
        await w.Runner.StartAsync(World.Item, "b1");
        var again = await w.Runner.StartAsync(World.Item, "b1");
        Assert.True(again.Ignored);
        Assert.Single(w.Fake.Files.Keys, k => k.EndsWith("Screening plan v1.docx"));
    }

    [Fact] // R: Annexure A in SharePoint is the exclusion list (ADR-27), its version is recorded
    public async Task Annexure_a_from_sharepoint_decides_the_exclusion()
    {
        using var w = new World();
        w.Options.AnnexureAPath = "Environmental Screenings/Annexure A.yaml";
        w.Fake.Files["Environmental Screenings/Annexure A.yaml"] = Encoding.UTF8.GetBytes(
            "name: Annexure A\nversion: '2026-10'\ncriteria:\n  - {id: A3, text: Packhouses, keywords: [packhouse]}\n");
        await w.Runner.StartAsync(World.Item, "b1");
        var r = await w.Runner.ResumeAsync(World.Item, Approve());
        Assert.Equal(Waits.XcoDecision, r.WaitingFor);
        var doc = Core.Documents.TextExtract.ToText(w.Fake.Files.First(k => k.Key.EndsWith("Compliance and KYC check.docx")).Value, "c.docx");
        Assert.Contains("2026-10", doc);
    }
}

/// <summary>A model stand-in that counts tool runs and answers nothing of substance.</summary>
public sealed class CountingLlm : Core.Llm.ILlm
{
    public static int ToolRuns;
    public CountingLlm() => ToolRuns = 0;
    public bool IsConfigured => true;
    public Task<string> CompleteAsync(string s, string u, CancellationToken ct = default) => Task.FromResult("Plan text.");
    public Task<T> ParseAsync<T>(string s, string u, CancellationToken ct = default) =>
        Task.FromResult(System.Text.Json.JsonSerializer.Deserialize<T>("{\"Hits\":[],\"Findings\":[],\"hits\":[],\"findings\":[]}")!);
    public Task<Core.Llm.ToolRun> RunToolsAsync(string s, string u, IReadOnlyList<Microsoft.Extensions.AI.AIFunction> t, CancellationToken ct = default)
    { Interlocked.Increment(ref ToolRuns); return Task.FromResult(new Core.Llm.ToolRun("{\"findings\": []}", [])); }
}
