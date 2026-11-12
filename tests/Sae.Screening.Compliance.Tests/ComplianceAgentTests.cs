using Sae.Screening.Core.Documents;

namespace Sae.Screening.Compliance.Tests;

public class ComplianceAgentTests
{
    private static Entity Client(string name, string? reg = null, string activity = "") => new("client", name, reg, activity);

    [Fact]
    public async Task Sub_category_match_flags_with_list_version()
    {
        var run = await ComplianceAgent.RunAsync([Client("Highveld Brewery", "2019/1/07", "brewing")]);
        Assert.Equal("flag", run.Status);
        var f = run.Findings[0];
        Assert.Equal("exclusion", f.Kind);
        Assert.Contains("brewery", f.Detail);
        Assert.Contains("version", f.Source);
    }

    [Fact]
    public async Task A_different_registration_number_is_another_company_so_a_note()
    {
        var run = await ComplianceAgent.RunAsync([Client("Acme Solar", "2020/2/07")],
            new StaticKycHits(new KycHit("Acme Solar", "sanctions", "SW p.1", Registration: "2019/9/07")));
        Assert.Equal("clear", run.Status);
        Assert.Equal("note", run.Findings[0].Severity);
    }

    [Fact] // review: a sanctions hit must never come out clear just because the report omits the number
    public async Task A_sanctions_hit_without_a_registration_number_fails_closed()
    {
        var run = await ComplianceAgent.RunAsync([Client("Acme Solar", "2020/2/07")],
            new StaticKycHits(new KycHit("Acme Solar", "sanctions", "SW p.1")));
        Assert.Equal("flag", run.Status);
        Assert.Contains("to confirm", run.Findings[0].Detail);
        var legal = await ComplianceAgent.RunAsync([Client("Acme Solar", "2020/2/07")],
            new StaticKycHits(new KycHit("Acme Solar", "legal", "SW p.2")));
        Assert.Equal("note", legal.Findings[0].Severity); // only sanctions and embargoes fail closed
    }

    [Theory] // review: registration formats in SearchWorks reports
    [InlineData("K2020/000001/07")]
    [InlineData("2020-000001-07")]
    [InlineData("2020/000001/7")]
    [InlineData("2020 / 000001 / 07")]
    public async Task Registration_formats_match(string reported)
    {
        var run = await ComplianceAgent.RunAsync([Client("Acme Solar", "2020/000001/07")],
            new StaticKycHits(new KycHit("Acme Solar", "sanctions", "SW p.1", Registration: reported)));
        Assert.Equal("flag", run.Status);
    }

    [Fact] // review: the issue that goes to Monday, Slack and the state carries no KYC details
    public async Task The_issue_has_categories_and_counts_only()
    {
        var run = await ComplianceAgent.RunAsync([Client("Acme Solar", "2020/2/07")],
            new StaticKycHits(new KycHit("Acme Solar", "legal", "SW p.4", "2020/2/07", "Director Jan van der Merwe sequestrated 2024")),
            project: new Project { ContractType = "PPA" });
        Assert.Equal("flag", run.Status);
        Assert.DoesNotContain("Merwe", run.Issue);
        Assert.Contains("legal (1)", run.Issue);
    }

    [Fact]
    public async Task Confirmed_kyc_hit_flags()
    {
        var run = await ComplianceAgent.RunAsync([Client("Acme Solar", "2020/2/07")],
            new StaticKycHits(new KycHit("Acme Solar", "sanctions", "SW p.1", "2020/2/07")));
        Assert.Equal("flag", run.Status);
    }

    [Fact]
    public async Task Parent_is_checked_too()
    {
        var run = await ComplianceAgent.RunAsync([Client("Clean Co", "1"), new Entity("parent", "Big Distillery Group", "2")]);
        Assert.Equal("flag", run.Status);
        Assert.Equal("Big Distillery Group", run.Findings[0].Entity);
    }

    [Fact]
    public void Annexure_a_from_word_is_split_into_versioned_criteria()
    {
        static byte[] Docx(params string[] lines)
        {
            var b = new DocxBuilder();
            foreach (var l in lines) b.Paragraph(l);
            return b.ToBytes();
        }
        var a = AnnexureLoader.Load(Docx("Annexure A: Exclusion list", "1. Production of alcoholic beverages",
            "2. Projects that clear primary or indigenous forest", "3. Coal mining"), "Annexure A.docx");
        Assert.Equal(3, a.Criteria.Count);
        Assert.StartsWith("Projects that clear", a.Criteria[1].Text);
        Assert.StartsWith("Annexure A.docx sha256:", a.Version);
        Assert.NotEqual(a.Version, AnnexureLoader.Load(Docx("1. Coal mining"), "Annexure A.docx").Version);
    }

    [Fact]
    public async Task Annexure_a_yaml_keywords_flag_deterministically()
    {
        var a = AnnexureLoader.Load("name: Annexure A\nversion: '3'\ncriteria:\n  - {id: A7, text: Coal, keywords: [coal]}\n"u8.ToArray(), "a.yaml");
        var run = await ComplianceAgent.RunAsync([Client("Karoo Coal Holdings")], annexure: a);
        Assert.Equal("flag", run.Status);
        Assert.Equal("A7", run.Findings[0].CriterionId);
        Assert.Equal("3", run.ListVersions["Annexure A"]);
    }

    [Fact]
    public async Task Contract_type_decides_whether_litigation_is_a_flag()
    {
        var hits = new StaticKycHits(new KycHit("Acme Solar", "legal", "SW p.4", "2020/2/07", "three open lawsuits"));
        Entity[] e = [Client("Acme Solar", "2020/2/07")];
        var ppa = await ComplianceAgent.RunAsync(e, hits, project: new Project { ContractType = "PPA" });
        var orp = await ComplianceAgent.RunAsync(e, hits, project: new Project { ContractType = "Outright purchase" });
        Assert.Equal("flag", ppa.Status);
        Assert.Equal("clear", orp.Status);
        Assert.Contains("note under contract type outright purchase", orp.Findings[0].Detail);
    }

    [Fact]
    public async Task Sanctions_flag_under_any_contract_type()
    {
        var run = await ComplianceAgent.RunAsync([Client("Acme Solar", "2020/2/07")],
            new StaticKycHits(new KycHit("Acme Solar", "sanctions", "SW p.1", "2020/2/07")),
            project: new Project { ContractType = "Outright purchase" });
        Assert.Equal("flag", run.Status);
    }

    [Fact]
    public async Task Online_research_findings_are_notes_and_low_confidence_is_unconfirmed()
    {
        var rules = ComplianceRules.Load();
        ResearchFn fake = (prompt, n, _) =>
        {
            Assert.Contains("Acme Solar", prompt);
            Assert.Equal(8, n);
            const string text = """
                Findings below.
                {"findings": [
                 {"category": "legal", "summary": "Fined by regulator", "source_url": "https://news.example/a", "source_date": "2026-05-01", "confidence": "high"},
                 {"category": "sanctions", "summary": "Similar name listed", "source_url": "https://list.example/b", "source_date": "2026-01-01", "confidence": "low"},
                 {"category": "legal", "summary": "No source"}]}
                """;
            return Task.FromResult<(string, IReadOnlyList<ResearchSource>)>((text,
                [new ResearchSource("https://news.example/a", ""), new ResearchSource("https://list.example/b", "")]));
        };
        var run = await ComplianceAgent.RunAsync([Client("Acme Solar", "2020/2/07")], rules: rules,
            research: new OnlineResearch(fake, rules), project: new Project { ContractType = "PPA" });
        var sev = run.Findings.ToDictionary(f => f.Source, f => f.Severity);
        Assert.Equal(new Dictionary<string, string> { ["https://news.example/a"] = "note", ["https://list.example/b"] = "note" }, sev);
        Assert.Equal("clear", run.Status);
        Assert.Contains("supplementary to SearchWorks", run.Findings[0].Detail);
    }

    [Fact]
    public async Task Unread_searchworks_report_is_never_silently_clear()
    {
        var hits = await SearchWorksReport.ReadAsync("Company A. Litigation: two pending lawsuits."u8.ToArray(), "SearchWorks.txt",
            [Client("A", "1")]);
        Assert.NotEmpty(hits);
        Assert.Equal("legal", hits[0].Category);
        Assert.Equal("1", hits[0].Registration);
        var run = await ComplianceAgent.RunAsync([Client("A", "1")], new StaticKycHits([.. hits]), project: new Project { ContractType = "PPA" });
        Assert.Equal("flag", run.Status);
        Assert.Empty(await SearchWorksReport.ReadAsync("Company A. No record found."u8.ToArray(), "SearchWorks.txt", [Client("A", "1")]));
    }

    [Fact]
    public async Task What_leaves_the_agent_has_no_kyc_details()
    {
        var run = await ComplianceAgent.RunAsync([Client("Acme Solar", "2020/2/07")],
            new StaticKycHits(new KycHit("Acme Solar", "sanctions", "SW p.1", "2020/2/07", "listed by OFAC")));
        var pub = ComplianceAgent.PublicSummary(run, "https://x");
        Assert.Equal(1, pub.Flags);
        Assert.Equal(["kyc"], pub.FlagKinds);
        Assert.DoesNotContain(typeof(Sae.Screening.Core.Domain.ComplianceSummary).GetProperties(), p => p.Name == "Findings");
    }

    [Fact]
    public async Task Check_document_decision_and_exco_message()
    {
        var run = await ComplianceAgent.RunAsync([Client("Highveld Brewery", "1")]);
        var fields = new Dictionary<string, string>
        {
            ["company_name"] = "Highveld Brewery",
            ["contract_type"] = "PPA",
            ["project_description"] = "rooftop PV",
        };
        var doc = ComplianceDocument.Build(run, fields);
        var text = TextExtract.ToText(doc, "x.docx");
        Assert.Contains("1. Verdict", text);
        Assert.Contains("FLAG", text);
        Assert.Contains("Waiting for EXCO", text);
        var doc2 = ComplianceDocument.AddDecision(doc, new("exception", "EXCO member", "2026-11-10", "funder accepts it", "slack"));
        var text2 = TextExtract.ToText(doc2, "x.docx");
        Assert.Contains("EXCO decision (recorded)", text2);
        Assert.Contains("funder accepts it", text2);
        var msg = ComplianceDocument.ExcoMessage(new Dictionary<string, string>(fields) { ["company_name"] = "ID 8001015009087" },
            ComplianceAgent.PublicSummary(run), "https://x");
        Assert.Contains("PPA", msg);
        Assert.Contains("rooftop PV", msg);
        Assert.DoesNotContain("8001015009087", msg);
    }

    [Fact]
    public void Monitoring_is_opt_in_and_stops_when_the_proposal_is_lost()
    {
        Assert.False(MonitoringRules.Wanted(new Dictionary<string, string>()));
        Assert.True(MonitoringRules.Wanted(new Dictionary<string, string> { ["monitor_client"] = "yes", ["proposal_status"] = "open" }));
        Assert.False(MonitoringRules.Wanted(new Dictionary<string, string> { ["monitor_client"] = "yes", ["proposal_status"] = "lost" }));
    }

    [Fact]
    public async Task Model_judges_criteria_without_keywords()
    {
        var a = AnnexureLoader.Load("1. Projects that clear primary forest\n"u8.ToArray(), "Annexure A.txt");
        var llm = new FakeLlm();
        llm.Parsed[typeof(ComplianceAgent.ExclusionAssessment)] = new ComplianceAgent.ExclusionAssessment
        {
            Hits = [new() { CriterionId = "A1", Applies = true, Reason = "clears forest", Evidence = "site is forest" }],
        };
        var run = await ComplianceAgent.RunAsync([Client("Forest Co", "1")], annexure: a, llm: llm);
        Assert.Equal("flag", run.Status);
        Assert.Equal("reasons", run.Reasons);
        Assert.Contains("clears forest", run.Findings[0].Detail);
    }
}

public class ComplianceReviewTests
{
    [Fact] // finding 12: online research text never raises an exclusion flag by keyword
    public async Task Researched_activities_never_flag_by_keyword()
    {
        var project = new Project { Description = "PV for a packhouse", ResearchedActivities = "We found no evidence that the company operates a brewery or winery." };
        var run = await ComplianceAgent.RunAsync([new Entity("client", "Acme Fruit", "2020/2/07")], new NoKycHits(), project: project);
        Assert.Equal("clear", run.Status);
    }

    [Fact] // finding 20: "No record" clears its own line, not the whole page
    public void No_record_clears_its_line_not_the_page()
    {
        var hits = SearchWorksReport.KeywordScan(["Sanctions: listed on the OFAC SDN list\nJudgments: No record found."], "Acme", "SW.pdf", "2020/2/07");
        Assert.Contains(hits, h => h.Category == "sanctions");
    }

    [Fact] // finding 7: names compare without legal suffixes and punctuation
    public void Names_compare_without_suffixes() =>
        Assert.Equal(ReportKyc.NormName("Example Agri (Pty) Ltd"), ReportKyc.NormName("EXAMPLE AGRI PTY LTD"));

    [Fact] // finding 7: a hit on a director or an unmatched name is never dropped
    public async Task An_unmatched_name_still_reaches_the_client()
    {
        var world = new Sae.Screening.Core.Testing.FakeWorld();
        world.Files["S/04 Compliance/SearchWorks report.txt"] = System.Text.Encoding.UTF8.GetBytes(
            "Director J Smith: sanctions listing on the OFAC SDN list");
        var kyc = new ReportKyc(world.AsConnectors(), "S/04 Compliance", [new Entity("client", "Example Agri (Pty) Ltd", "2020/2/07")], null);
        var hits = await kyc.CheckAsync(new Entity("client", "Example Agri (Pty) Ltd", "2020/2/07"));
        Assert.Contains(hits, h => h.Category == "sanctions");
    }
}
