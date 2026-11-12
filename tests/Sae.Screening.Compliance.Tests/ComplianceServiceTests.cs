using System.Text.Json;
using Sae.Screening.Core.Config;
using Sae.Screening.Core.Llm;
using Sae.Screening.Core.Ports;
using Sae.Screening.Core.Testing;

namespace Sae.Screening.Compliance.Tests;

public class ComplianceServiceTests
{
    private static Dictionary<string, string> Fields() => new()
    {
        ["company_name"] = "Acme Solar",
        ["company_registration"] = "2020/2/07",
        ["contract_type"] = "PPA",
        ["site_name"] = "F",
        ["site_id"] = "1",
        ["project_description"] = "packhouse PV",
    };

    [Fact]
    public async Task Without_a_model_the_check_runs_and_writes_the_document()
    {
        var world = new FakeWorld();
        var svc = new ComplianceService(world.AsConnectors(), new ScreeningOptions(), new NoLlm());
        var check = await svc.RunAsync(Fields(), "Environmental Screenings/F 1");
        Assert.Equal("clear", check.Run.Status);
        Assert.EndsWith("04 Compliance/Compliance and KYC check.docx", check.DocUrl);
        Assert.Equal(check.DocUrl, check.Summary.DocUrl);
        Assert.Null(check.Summary.Slack);
        Assert.True(world.Files.ContainsKey("Environmental Screenings/F 1/04 Compliance/Compliance and KYC check.docx"));
    }

    [Fact]
    public async Task Searchworks_api_results_are_saved_in_the_folder_and_read()
    {
        var world = new FakeWorld();
        world.SearchWorksResults["2020/2/07"] = new NamedFile("SearchWorks company report 2020207.txt", "Acme Solar: sanctions listing found"u8.ToArray());
        var check = await new ComplianceService(world.AsConnectors(), new ScreeningOptions(), new NoLlm()).RunAsync(Fields(), "S/F 1");
        Assert.Equal("flag", check.Run.Status);
        Assert.True(world.Files.ContainsKey("S/F 1/04 Compliance/SearchWorks company report 2020207.txt"));
    }

    [Fact]
    public async Task Annexure_a_is_read_from_sharepoint()
    {
        var world = new FakeWorld();
        world.Files["Environmental Screenings/Annexure A.yaml"] =
            "name: Annexure A\nversion: '2026-10'\ncriteria:\n  - {id: A3, text: Packhouses, keywords: [packhouse]}\n"u8.ToArray();
        var opts = new ScreeningOptions { AnnexureAPath = "Environmental Screenings/Annexure A.yaml" };
        var check = await new ComplianceService(world.AsConnectors(), opts, new NoLlm()).RunAsync(Fields(), "S/F 1");
        Assert.Equal("flag", check.Run.Status);
        Assert.Equal("2026-10", check.Summary.ListVersions["Annexure A"]);
    }

    [Fact]
    public async Task Tools_are_used_and_web_findings_stay_notes_and_private_individuals_are_not_researched()
    {
        var world = new FakeWorld();
        var llm = new FakeLlm();
        llm.Tools = (user, tools) =>
        {
            var names = tools.Select(t => t.Name).ToHashSet();
            Assert.Superset(new HashSet<string> { "web_search", "web_extract", "sharepoint_search", "sharepoint_read", "searchworks_company_lookup" }, names);
            if (user.Contains("exclusion check"))
                return Task.FromResult(new ToolRun("Packhouse operator; no alcohol.", [new ToolCall("web_search", "{}", "[]")]));
            var output = JsonSerializer.Serialize(new[] { new WebResult("t", "https://n.example/a", "c") });
            return Task.FromResult(new ToolRun(
                """{"findings": [{"category": "legal", "summary": "fined", "source_url": "https://n.example/a", "source_date": "2026", "confidence": "high"}]}""",
                [new ToolCall("web_search", "{}", output)]));
        };
        var svc = new ComplianceService(world.AsConnectors(), new ScreeningOptions(), llm);
        var check = await svc.RunAsync(Fields(), "S/F 1");
        Assert.Equal("clear", check.Run.Status);
        var web = check.Run.Findings.Where(f => f.Source.StartsWith("https://")).ToList();
        Assert.NotEmpty(web);
        Assert.All(web, f => Assert.Equal("note", f.Severity));
        Assert.Equal(2, llm.ToolPrompts.Count); // exclusion clarification, then supplementary KYC research

        llm.ToolPrompts.Clear();
        await svc.RunAsync(new Dictionary<string, string>(Fields()) { ["private_individual"] = "yes" }, "S/F 1");
        Assert.Empty(llm.ToolPrompts); // POPIA: no online research on a private individual
    }

    [Fact]
    public async Task Research_tools_work_over_the_fake_world()
    {
        var world = new FakeWorld();
        world.Web["acme"] = [new WebResult("Acme fined", "https://n.example/a", "fined")];
        world.Files["Knowledge/IFC exclusion list.txt"] = "Alcohol: excluded above 10% of revenue"u8.ToArray();
        var tools = ResearchTools.Create(world.AsConnectors()).ToDictionary(t => t.Name);
        var web = (await tools["web_search"].InvokeAsync(new() { ["query"] = "Acme Solar news" }))?.ToString() ?? "";
        Assert.Contains("https://n.example/a", web);
        var found = (await tools["sharepoint_search"].InvokeAsync(new() { ["query"] = "alcohol" }))?.ToString() ?? "";
        Assert.Contains("Knowledge/IFC exclusion list.txt", found);
        var read = (await tools["sharepoint_read"].InvokeAsync(new() { ["path"] = "Knowledge/IFC exclusion list.txt" }))?.ToString() ?? "";
        Assert.Contains("10% of revenue", read);
        var sw = (await tools["searchworks_company_lookup"].InvokeAsync(new() { ["name"] = "Acme" }))?.ToString() ?? "";
        Assert.Contains("no SearchWorks result", sw);
        Assert.Contains(ResearchTools.Sources([new ToolCall("web_search", "{}", web)]), s => s.Url == "https://n.example/a");
    }

    [Fact]
    public void Tool_output_is_capped()
    {
        Assert.EndsWith("[... truncated]", ResearchTools.Cap(new string('x', 50_000)));
    }
}
