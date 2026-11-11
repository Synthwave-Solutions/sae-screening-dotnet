using System.ComponentModel;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Sae.Screening.Core.Domain;
using Sae.Screening.Core.Llm;
using Sae.Screening.Core.Ports;

namespace Sae.Screening.Compliance;

/// <summary>
/// The tools the agent calls while it researches (ADR-56, ADR-57, ADR-58): web_search and web_extract (Tavily),
/// sharepoint_search and sharepoint_read (limited to the research folders by the connector), and
/// searchworks_company_lookup. Web queries are redacted; output is capped so one document cannot flood the context.
/// </summary>
public static class ResearchTools
{
    public const int Limit = 12_000;

    public static string Cap(string text) => text.Length <= Limit ? text : text[..Limit] + "\n[... truncated]";

    private static async Task<string> Safe(Func<Task<string>> f)
    {
        try { return Cap(await f()); }
        catch (Exception ex) { var m = $"error: {ex.GetType().Name}: {ex.Message}"; return m.Length > 1000 ? m[..1000] : m; }
    }

    public static IReadOnlyList<AIFunction> Create(Connectors c, bool sharepoint = true, bool searchworks = true)
    {
        var tools = new List<AIFunction>
        {
            AIFunctionFactory.Create(
                ([Description("what to search for")] string query, [Description("general or news")] string topic = "general",
                 [Description("1 to 20")] int max_results = 8) =>
                    Safe(async () => JsonSerializer.Serialize(await c.Web.SearchAsync(Privacy.Redact(query), Math.Clamp(max_results, 1, 20),
                        topic == "news" ? "news" : "general"))),
                "web_search",
                "Search the web (Tavily). Returns title, url, content snippet and published date per result. Use 'news' for recent events about a company."),
            AIFunctionFactory.Create(
                ([Description("up to 5 urls from web_search")] string[] urls, [Description("what you are looking for on the pages")] string? query = null) =>
                    Safe(async () => JsonSerializer.Serialize(await c.Web.ExtractAsync(urls.Take(5).ToList(), query))),
                "web_extract", "Read the full text of up to 5 web pages found with web_search."),
        };
        if (sharepoint)
        {
            tools.Add(AIFunctionFactory.Create(
                (string query) => Safe(async () => JsonSerializer.Serialize(await c.SharePoint.SearchAsync(query))),
                "sharepoint_search",
                "Search Solar Africa's screening SharePoint (file names and content) in the folders the agent may read: the " +
                "screenings and the knowledge folders (Annexure A, exclusion criteria such as the IFC list, method notes)."));
            tools.Add(AIFunctionFactory.Create(
                (string path) => Safe(() => c.SharePoint.ReadTextAsync(path)),
                "sharepoint_read", "Read a document from SharePoint as text (Word, PDF, text). Use a path from sharepoint_search."));
        }
        if (searchworks)
            tools.Add(AIFunctionFactory.Create(
                (string name) => Safe(async () =>
                {
                    var got = await c.SearchWorks.CallAsync("company_lookup", name);
                    return got is null ? "no SearchWorks result (not configured or no match)" : System.Text.Encoding.UTF8.GetString(got.Content);
                }),
                "searchworks_company_lookup", "Look a company up in SearchWorks (CIPC) by name, to find its registration number and status."));
        return tools;
    }

    /// <summary>The web pages and SharePoint documents the agent actually used, from the tool log.</summary>
    public static IReadOnlyList<ResearchSource> Sources(IReadOnlyList<ToolCall> calls)
    {
        var sources = new List<ResearchSource>();
        foreach (var call in calls)
        {
            try
            {
                if (call.Tool == "web_search")
                {
                    var json = Unwrap(call.Output);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                        foreach (var r in doc.RootElement.EnumerateArray())
                            if (Prop(r, "Url", "url") is { Length: > 0 } url) sources.Add(new ResearchSource(url, Prop(r, "Title", "title")));
                }
                else if (call.Tool is "web_extract" or "sharepoint_read")
                {
                    using var doc = JsonDocument.Parse(call.Input);
                    var args = doc.RootElement;
                    if (call.Tool == "web_extract" && args.TryGetProperty("urls", out var urls) && urls.ValueKind == JsonValueKind.Array)
                        sources.AddRange(urls.EnumerateArray().Select(u => new ResearchSource(u.GetString() ?? "", "")));
                    if (call.Tool == "sharepoint_read" && args.TryGetProperty("path", out var p))
                        sources.Add(new ResearchSource($"sharepoint:{p.GetString()}", "SharePoint"));
                }
            }
            catch (JsonException) { }
        }
        return sources;
    }

    private static string Prop(JsonElement e, string a, string b) =>
        e.TryGetProperty(a, out var v) || e.TryGetProperty(b, out v) ? v.ToString() : "";

    /// <summary>A tool result may arrive as a JSON string that holds JSON: unwrap it.</summary>
    private static string Unwrap(string output)
    {
        var t = output.Trim();
        if (t.StartsWith('"'))
            try { return JsonSerializer.Deserialize<string>(t) ?? t; } catch (JsonException) { }
        return t;
    }
}
