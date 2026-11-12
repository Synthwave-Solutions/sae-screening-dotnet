using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sae.Screening.Core.Config;

namespace Sae.Screening.Connectors.Tests;

public class SlackTests
{
    [Fact]
    public void Signature_is_valid_only_with_the_right_secret_and_fresh_timestamp()
    {
        var body = Encoding.UTF8.GetBytes("{\"a\":1}");
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var ts = now.ToUnixTimeSeconds().ToString();
        var sig = SlackSignature.Sign("s3cret", ts, body);
        Assert.True(SlackSignature.Verify("s3cret", ts, sig, body, now));
        Assert.False(SlackSignature.Verify("other", ts, sig, body, now));
        Assert.False(SlackSignature.Verify("s3cret", ts, sig, body, now.AddMinutes(10)));
        Assert.False(SlackSignature.Verify("s3cret", "not-a-number", sig, body, now));
    }

    [Fact]
    public async Task Post_flag_sends_metadata_with_the_screening_id_and_returns_the_permalink()
    {
        var http = new FakeHttp((req, _) => req.RequestUri!.AbsolutePath.EndsWith("chat.postMessage")
            ? FakeHttp.Json("{\"ok\":true,\"channel\":\"CEXCO\",\"ts\":\"1700.1\"}")
            : FakeHttp.Json("{\"ok\":true,\"permalink\":\"https://slack/p1\"}"));
        var slack = new SlackClient(http.Client(), new ScreeningOptions { SlackExcoChannelId = "CEXCO" },
            new DictSecrets(new() { ["slack-bot-token"] = "xoxb-1" }));
        var thread = await slack.PostFlagAsync("flag", "42");
        Assert.Equal(("CEXCO", "1700.1", "https://slack/p1"), (thread.Channel, thread.Ts, thread.Permalink));
        var post = JsonDocument.Parse(http.Calls[0].Body).RootElement;
        Assert.Equal("sae_screening_flag", post.GetProperty("metadata").GetProperty("event_type").GetString());
        Assert.Equal("42", post.GetProperty("metadata").GetProperty("event_payload").GetProperty("screening_id").GetString());
        Assert.Equal("Bearer xoxb-1", http.Calls[0].Request.Headers.Authorization!.ToString());
        Assert.Contains("message_ts=1700.1", http.Calls[1].Request.RequestUri!.Query);
    }

    [Fact]
    public async Task Thread_lookup_reads_the_metadata_and_errors_surface()
    {
        var http = new FakeHttp((req, _) => FakeHttp.Json(
            "{\"ok\":true,\"messages\":[{\"ts\":\"1\",\"metadata\":{\"event_type\":\"sae_screening_flag\",\"event_payload\":{\"screening_id\":\"7\"}}}]}"));
        var slack = new SlackClient(http.Client(), new ScreeningOptions { SlackExcoChannelId = "C" }, new DictSecrets(new() { ["slack-bot-token"] = "t" }));
        Assert.Equal("7", await slack.ScreeningForThreadAsync("1"));
        var bad = new SlackClient(new FakeHttp((_, _) => FakeHttp.Json("{\"ok\":false,\"error\":\"not_in_channel\"}")).Client(),
            new ScreeningOptions(), new DictSecrets(new() { ["slack-bot-token"] = "t" }));
        var ex = await Assert.ThrowsAsync<SlackClient.SlackException>(() => bad.ReplyAsync("1", "x"));
        Assert.Contains("not_in_channel", ex.Message);
    }
}

public class MondayTests
{
    private static string B64(string s) => MondayOAuth.Base64Url(Encoding.UTF8.GetBytes(s));

    private static string Jwt(string secret, long exp)
    {
        var head = B64("{\"alg\":\"HS256\",\"typ\":\"JWT\"}");
        var payload = B64($"{{\"exp\":{exp}}}");
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return $"{head}.{payload}.{MondayOAuth.Base64Url(h.ComputeHash(Encoding.UTF8.GetBytes($"{head}.{payload}")))}";
    }

    [Fact]
    public void Webhook_jwt_is_verified_with_the_signing_secret_and_expiry()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var token = Jwt("sign", now.ToUnixTimeSeconds() + 60);
        Assert.True(MondayOAuth.VerifyWebhook(token, "sign", now));
        Assert.True(MondayOAuth.VerifyWebhook("Bearer " + token, "sign", now));
        Assert.False(MondayOAuth.VerifyWebhook(token, "other", now));
        Assert.False(MondayOAuth.VerifyWebhook(Jwt("sign", now.ToUnixTimeSeconds() - 1), "sign", now));
        Assert.False(MondayOAuth.VerifyWebhook(null, "sign", now));
        Assert.False(MondayOAuth.VerifyWebhook("garbage", "sign", now));
    }

    [Fact]
    public async Task Token_store_authorise_url_and_not_authorised_error()
    {
        var file = Path.Combine(Path.GetTempPath(), $"monday-{Guid.NewGuid():N}.json");
        var options = new ScreeningOptions { MondayClientId = "cid" };
        var http = new FakeHttp((req, body) => FakeHttp.Json("{\"access_token\":\"tok\",\"refresh_token\":\"r\",\"scope\":\"boards:read\"}"));
        var oauth = new MondayOAuth(http.Client(), options, new DictSecrets(new() { ["monday-client-secret"] = "cs" }), new FileMondayTokenStore(file));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => oauth.AccessTokenAsync());
        Assert.Contains("not authorised", ex.Message);
        var url = oauth.AuthorizeUrl("https://x/cb", out var state);
        Assert.StartsWith(MondayOAuth.AuthorizeEndpoint, url);
        Assert.Contains("client_id=cid", url);
        Assert.Contains($"state={state}", url);
        var token = await oauth.ExchangeCodeAsync("code1", "https://x/cb");
        Assert.Equal("tok", await oauth.AccessTokenAsync());
        Assert.Equal("r", token.RefreshToken);
        Assert.Contains("code=code1", http.Calls[0].Body);
        Assert.Contains("client_secret=cs", http.Calls[0].Body);
        File.Delete(file);
    }

    [Fact]
    public async Task Without_the_oauth_app_the_personal_api_key_is_used()
    {
        var oauth = new MondayOAuth(new HttpClient(), new ScreeningOptions(), new DictSecrets(new() { ["monday-api-key"] = "k" }),
            new FileMondayTokenStore(Path.GetTempFileName() + ".none"));
        Assert.Equal("k", await oauth.AccessTokenAsync());
    }

    [Fact]
    public async Task Get_item_parses_people_files_and_text()
    {
        var item = new
        {
            data = new
            {
                items = new[] { new { id = "1", name = "Farm", board = new { id = "9" }, column_values = new object[] {
                    new { id = "sales_rep", text = "Jane", value = "{\"personsAndTeams\":[{\"id\":101,\"kind\":\"person\"}]}" },
                    new { id = "spatial_data", text = "https://x", value = "{\"files\":[{\"name\":\"farm.kml\",\"assetId\":5}]}" },
                    new { id = "site_id", text = "SAE-1", value = (string?)null },
                } } },
            },
        };
        var http = new FakeHttp((_, _) => FakeHttp.Json(JsonSerializer.Serialize(item)));
        var oauth = new MondayOAuth(new HttpClient(), new ScreeningOptions(), new DictSecrets(new() { ["monday-api-key"] = "k" }),
            new FileMondayTokenStore(Path.GetTempFileName() + ".none"));
        var monday = new MondayClient(http.Client(), new ScreeningOptions { MondayApiVersion = "2025-04" }, oauth);
        var got = await monday.GetItemAsync("1");
        Assert.Equal("101", got.Fields["sales_rep"]);
        Assert.Equal("farm.kml", got.Fields["spatial_data"]);
        Assert.Equal("SAE-1", got.Fields["site_id"]);
        Assert.Equal("9", got.BoardId);
        var req = http.Calls[0].Request;
        Assert.Equal("k", string.Join("", req.Headers.GetValues("Authorization")));
        Assert.Equal("2025-04", string.Join("", req.Headers.GetValues("API-Version")));
    }

    [Fact]
    public async Task Graphql_errors_are_raised()
    {
        var http = new FakeHttp((_, _) => FakeHttp.Json("{\"errors\":[{\"message\":\"bad\"}]}"));
        var oauth = new MondayOAuth(new HttpClient(), new ScreeningOptions(), new DictSecrets(new() { ["monday-api-key"] = "k" }),
            new FileMondayTokenStore(Path.GetTempFileName() + ".none"));
        var monday = new MondayClient(http.Client(), new ScreeningOptions(), oauth);
        await Assert.ThrowsAsync<MondayClient.MondayException>(() => monday.MoveToLaneAsync("1", "Done"));
    }
}

public class TavilyTests
{
    [Fact]
    public async Task Search_redacts_clamps_and_maps()
    {
        var http = new FakeHttp((_, _) => FakeHttp.Json(
            "{\"results\":[{\"title\":\"T\",\"url\":\"https://n.example/a\",\"content\":\"c\",\"published_date\":\"2026-05-01\",\"score\":0.9}]}"));
        var tavily = new TavilyClient(http.Client(), new DictSecrets(new() { ["tavily-api-key"] = "tvly-test" }));
        var results = await tavily.SearchAsync("Acme Solar director 8001015009087 lawsuit", 50, "news");
        var body = JsonDocument.Parse(http.Calls[0].Body).RootElement;
        Assert.DoesNotContain("8001015009087", body.GetProperty("query").GetString());
        Assert.Equal(20, body.GetProperty("max_results").GetInt32());
        Assert.False(body.TryGetProperty("country", out _));
        Assert.Equal("Bearer tvly-test", http.Calls[0].Request.Headers.Authorization!.ToString());
        Assert.EndsWith("/search", http.Calls[0].Request.RequestUri!.AbsolutePath);
        Assert.Equal("https://n.example/a", Assert.Single(results).Url);
        Assert.Equal("2026-05-01", results[0].PublishedDate);

        await tavily.SearchAsync("Acme Solar", 0);
        var general = JsonDocument.Parse(http.Calls[1].Body).RootElement;
        Assert.Equal("south africa", general.GetProperty("country").GetString());
        Assert.Equal(1, general.GetProperty("max_results").GetInt32());
    }

    [Fact]
    public async Task Extract_returns_pages_and_failures()
    {
        var http = new FakeHttp((_, _) => FakeHttp.Json(
            "{\"results\":[{\"url\":\"https://a\",\"raw_content\":\"text\"}],\"failed_results\":[{\"url\":\"https://b\",\"error\":\"timeout\"}]}"));
        var tavily = new TavilyClient(http.Client(), new DictSecrets(new() { ["tavily-api-key"] = "k" }));
        var pages = await tavily.ExtractAsync(["https://a", "https://b"]);
        Assert.Equal("text", pages[0].Content);
        Assert.Equal("timeout", pages[1].Error);
        Assert.Equal("markdown", JsonDocument.Parse(http.Calls[0].Body).RootElement.GetProperty("format").GetString());
        Assert.False(new TavilyClient(new HttpClient(), new DictSecrets(new())).Configured);
    }
}

public class SearchWorksTests
{
    private static SearchWorksConfig Config() => new()
    {
        Auth = new SearchWorksAuth { Type = "header", Header = "x-api-key" },
        Searches = new()
        {
            ["compliance_screening"] = new SearchWorksSearch
            {
                Method = "POST",
                Path = "/compliance/screening",
                Returns = "json",
                Body = new() { ["entityName"] = "{name}", ["registrationNumber"] = "{registration}", ["entityType"] = "company" },
            },
        },
    };

    [Fact]
    public async Task Not_configured_calls_nothing()
    {
        var http = new FakeHttp((_, _) => throw new InvalidOperationException("must not be called"));
        var sw = new SearchWorksClient(http.Client(), new ScreeningOptions(), new DictSecrets(new()), Config());
        Assert.False(sw.Configured);
        Assert.Null(await sw.CallAsync("compliance_screening", "Acme"));
        Assert.Empty(http.Calls);
    }

    [Fact]
    public async Task Configured_call_builds_url_body_and_header()
    {
        var http = new FakeHttp((_, _) => FakeHttp.Json("{\"hits\":[{\"list\":\"OFAC\"}]}"));
        var sw = new SearchWorksClient(http.Client(), new ScreeningOptions { SearchWorksApiUrl = "https://sw.example/api" },
            new DictSecrets(new() { ["searchworks-api-key"] = "k" }), Config());
        var file = await sw.CallAsync("compliance_screening", "Acme Solar", "2020/2/07");
        var (req, body) = http.Calls[0];
        Assert.Equal("https://sw.example/api/compliance/screening", req.RequestUri!.ToString());
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("k", string.Join("", req.Headers.GetValues("x-api-key")));
        var json = JsonDocument.Parse(body).RootElement;
        Assert.Equal("Acme Solar", json.GetProperty("entityName").GetString());
        Assert.Equal("2020/2/07", json.GetProperty("registrationNumber").GetString());
        Assert.NotNull(file);
        Assert.Equal("SearchWorks compliance screening 2020207.json", file!.Name);
        Assert.Equal("OFAC", JsonDocument.Parse(file.Content).RootElement.GetProperty("hits")[0].GetProperty("list").GetString());
    }

    [Fact]
    public async Task Not_found_returns_null_and_unknown_search_throws()
    {
        var http = new FakeHttp((_, _) => new HttpResponseMessage(HttpStatusCode.NotFound));
        var sw = new SearchWorksClient(http.Client(), new ScreeningOptions { SearchWorksApiUrl = "https://sw" },
            new DictSecrets(new() { ["searchworks-api-key"] = "k" }), Config());
        Assert.Null(await sw.CallAsync("compliance_screening", "X"));
        await Assert.ThrowsAsync<ArgumentException>(() => sw.CallAsync("nope", "X"));
    }

    [Fact]
    public void The_shipped_config_has_the_three_searches()
    {
        Sae.Screening.Core.Resources.Root = Path.Combine(AppContext.BaseDirectory, "resources");
        if (!Directory.Exists(Sae.Screening.Core.Resources.Root))
            Sae.Screening.Core.Resources.Root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../resources"));
        var config = Sae.Screening.Core.Resources.Yaml<SearchWorksConfig>("board", "searchworks.yaml");
        Assert.Equal("header", config.Auth.Type);
        Assert.Contains("company_report", config.Searches.Keys);
        Assert.Contains("compliance_screening", config.Searches.Keys);
        Assert.Contains("company_lookup", config.Searches.Keys);
        Assert.Equal("pdf", config.Searches["company_report"].Returns);
    }
}

public class SharePointTests
{
    [Fact]
    public async Task Reading_is_limited_to_the_research_folders()
    {
        var http = new FakeHttp((_, _) => throw new InvalidOperationException("must not be called"));
        var sp = new SharePointClient(http.Client(),
            new ScreeningOptions { SharePointResearchPaths = "Environmental Screenings, Knowledge/Exclusions" }, new DictSecrets(new()));
        Assert.True(sp.Allowed("Environmental Screenings/Farm 1/04 Compliance/x.docx"));
        Assert.True(sp.Allowed("/Knowledge/Exclusions/IFC list.pdf"));
        Assert.False(sp.Allowed("HR/salaries.xlsx"));
        Assert.False(sp.Allowed("Environmental Screenings Old/x.docx"));
        await Assert.ThrowsAsync<SharePointAccessException>(() => sp.ReadTextAsync("HR/salaries.xlsx"));
        Assert.Empty(http.Calls);
    }
}

public class LlmFactoryTests
{
    [Fact]
    public void No_provider_configured_gives_the_rules_only_mode()
    {
        Assert.False(LlmFactory.Create(new ScreeningOptions { FoundryResource = "" }, new DictSecrets(new())).IsConfigured);
        Assert.False(LlmFactory.Create(new ScreeningOptions { LlmProvider = "none" }, new DictSecrets(new())).IsConfigured);
        Assert.False(LlmFactory.Create(new ScreeningOptions { LlmProvider = "azure_openai" }, new DictSecrets(new())).IsConfigured);
    }

    [Fact]
    public void Foundry_with_a_key_and_azure_openai_with_a_key_build_a_model()
    {
        Assert.True(LlmFactory.Create(new ScreeningOptions { FoundryResource = "res" },
            new DictSecrets(new() { ["foundry-api-key"] = "k" })).IsConfigured);
        Assert.True(LlmFactory.Create(new ScreeningOptions
        {
            LlmProvider = "azure_openai",
            AzureOpenAiEndpoint = "https://x.openai.azure.com",
            AzureOpenAiDeployment = "gpt",
        }, new DictSecrets(new() { ["azure-openai-api-key"] = "k" })).IsConfigured);
    }
}
