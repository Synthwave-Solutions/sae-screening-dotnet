using DocumentFormat.OpenXml.Packaging;
using Sae.Screening.Core;
using Sae.Screening.Core.Config;
using Sae.Screening.Core.Documents;
using Sae.Screening.Core.Domain;

namespace Sae.Screening.Tests;

/// <summary>The shared building blocks: POPIA redaction, the reply rules, settings, documents.</summary>
public class CoreTests
{
    [Theory]
    [InlineData("ID 8001015009087 on file", "ID [ID number] on file")]          // Luhn-valid SA ID
    [InlineData("order 8001015009088", "order 8001015009088")]                  // 13 digits, not a valid ID
    [InlineData("reg 2020/000001/07", "reg 2020/000001/07")]                    // company registration stays
    [InlineData("mail jan@x.co.za now", "mail [email] now")]
    [InlineData("call 082 123 4567", "call [phone]")]
    [InlineData("call +27 82 123 4567", "call [phone]")]
    [InlineData("passport no: A1234567", "passport no: [passport number]")]
    public void Privacy_redacts_personal_data_but_not_company_data(string input, string expected) =>
        Assert.Equal(expected, Privacy.Redact(input));

    [Fact]
    public void Privacy_handles_empty_text() => Assert.Equal("", Privacy.Redact(null));

    [Theory]
    [InlineData("Approved", true)]
    [InlineData("approve, go ahead", true)]
    [InlineData("Please add the servitudes", false)]
    public void Plan_answers(string text, bool approved)
    {
        var a = Commands.ParsePlan(text);
        Assert.Equal(approved, a.Approved);
        Assert.Equal(approved ? "" : text, a.Feedback);
    }

    [Theory]
    [InlineData("updated", true)]
    [InlineData("I added the KML", true)]
    [InlineData("will do tomorrow", false)]
    public void Missing_information_answers(string text, bool expected) => Assert.Equal(expected, Commands.ParseMissingInfo(text));

    [Theory]
    [InlineData("XCO: exception", "exception")]
    [InlineData("xco : not compliant", "not_compliant")]
    [InlineData("Happy to proceed on these grounds: the funder accepts it", "exception")]
    [InlineData("We are not happy with this", "not_compliant")]
    [InlineData("Declined", "not_compliant")]
    [InlineData("Can we discuss on Thursday?", null)]
    [InlineData("", null)]
    public void Exco_answers(string text, string? expected) => Assert.Equal(expected, Commands.ParseExco(text));

    [Fact]
    public void Approvers_and_research_roots_are_parsed_from_settings()
    {
        var o = new ScreeningOptions { ExcoApproverSlackIds = " U1, U2 ,", SharePointResearchPaths = "/Environmental Screenings/, Knowledge" };
        Assert.Equal(["U1", "U2"], o.ExcoApprovers.OrderBy(x => x));
        Assert.Equal(["Environmental Screenings", "Knowledge"], o.ResearchRoots);
    }

    [Fact]
    public void Prompt_placeholders_are_filled_longest_first()
    {
        Assert.Equal("Acme (2020/1/07)", Resources.Fill("$entity ($entity_registration)",
            new Dictionary<string, string> { ["entity"] = "Acme", ["entity_registration"] = "2020/1/07" }));
    }

    [Fact]
    public void Every_team_owned_resource_is_shipped_with_the_binaries()
    {
        foreach (var f in new[] { "compliance/rules.yaml", "compliance/instructions.md", "compliance/prompts/research.md",
                                  "spatial/layer_catalogue.yaml", "spatial/triggers.yaml", "intake/requirements.yaml",
                                  "dffe/theme_map.yaml", "coordinator/plan.md", "board/board.yaml", "board/searchworks.yaml",
                                  "board/slack-app-manifest.yaml" })
            Assert.True(File.Exists(Resources.Path_(f.Split('/'))), f);
    }

    [Fact]
    public void Word_documents_round_trip_and_sections_can_be_appended()
    {
        var doc = new DocxBuilder().Title("T").Heading("H").Paragraph("body text").Bullet("point")
            .Table(["A", "B"], [["1", "2"]]).ToBytes();
        var text = TextExtract.ToText(doc, "x.docx");
        Assert.Contains("body text", text);
        Assert.Contains("1 | 2", text);
        var more = DocxBuilder.Append(doc, d => d.Heading("Decision").Paragraph("exception granted"));
        using var w = WordprocessingDocument.Open(new MemoryStream(more), false);
        Assert.Contains("exception granted", w.MainDocumentPart!.Document!.Body!.InnerText);
        Assert.Contains("body text", w.MainDocumentPart.Document.Body.InnerText);
    }

    [Fact]
    public void Unknown_file_types_are_reported_not_guessed() =>
        Assert.Contains("cannot be read", TextExtract.ToText([1, 2, 3], "layers.xlsx"));
}

/// <summary>The review's examples (finding 2, 3, 15, 22): every one is a table row.</summary>
public class ParserAndPrivacyReviewTests
{
    [Theory]
    [InlineData("No problem, go ahead", "exception")]
    [InlineData("No objection from me", "exception")]
    [InlineData("No issues, approved", "exception")]
    [InlineData("Approved, not a no-go", "exception")]
    [InlineData("We should not proceed with this one", "not_compliant")]
    [InlineData("I would not approve this", "not_compliant")]
    [InlineData("Not fine, the funder excludes alcohol", "not_compliant")]
    [InlineData("no.", "not_compliant")]
    [InlineData("Hold on, don't approve yet, checking with legal", null)]
    [InlineData("Ok, let me check with the funder first", null)]
    [InlineData("Can we proceed?", null)]
    [InlineData("Is this approved?", null)]
    [InlineData("[Screening agent] Compliance and KYC check done: FLAG. An okay continues the screening", null)]
    public void Exco_replies(string text, string? expected) => Assert.Equal(expected, Commands.ParseExco(text));

    [Theory]
    [InlineData("Not approved, please add the servitudes", false)]
    [InlineData("Don't approve yet", false)]
    [InlineData("Can I approve this?", false)]
    [InlineData("[Screening agent] reply 'approved' to start", false)]
    [InlineData("Approved", true)]
    public void Plan_replies(string text, bool approved) => Assert.Equal(approved, Commands.ParsePlan(text).Approved);

    [Theory]
    [InlineData("not done yet", false)]
    [InlineData("[Screening agent] reply that it is updated", false)]
    [InlineData("done, the KML is on the item", true)]
    public void Missing_info_replies(string text, bool expected) => Assert.Equal(expected, Commands.ParseMissingInfo(text));

    [Theory]
    [InlineData("(082) 123-4567")]
    [InlineData("+27 (0)82 123 4567")]
    [InlineData("27821234567")]
    [InlineData("082.123.4567")]
    public void Phone_formats_are_redacted(string phone) => Assert.Equal("call [phone]", Privacy.Redact($"call {phone}"));

    [Theory]
    [InlineData("800101 5009 087")]
    [InlineData("800101-5009-087")]
    [InlineData("8001015009087")]
    public void Id_number_formats_are_redacted(string id) => Assert.Equal("ID [ID number]", Privacy.Redact($"ID {id}"));
}
