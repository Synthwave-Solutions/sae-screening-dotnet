using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Sae.Screening.Core.Config;
using Sae.Screening.Core.Domain;
using Sae.Screening.Core.Ports;

namespace Sae.Screening.Connectors;

/// <summary>
/// Tavily web search and extract (ADR-56): supplementary online research for any model provider.
/// Tavily is outside the tenant: queries carry company names and activities, never personal data
/// (every query is redacted, and private individuals are not researched online).
/// API: POST https://api.tavily.com/search and /extract, Authorization: Bearer (Key Vault: tavily-api-key).
/// </summary>
public sealed class TavilyClient(HttpClient http, ISecrets secrets, string baseUrl = "https://api.tavily.com") : IWebResearch
{
    public bool Configured => !string.IsNullOrEmpty(secrets.TryGet("tavily-api-key"));

    private async Task<JsonElement> PostAsync(string path, object body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + path) { Content = JsonContent.Create(body) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secrets.Get("tavily-api-key"));
        using var r = await http.SendAsync(req, ct);
        r.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        return doc.RootElement.Clone();
    }

    public async Task<IReadOnlyList<WebResult>> SearchAsync(string query, int maxResults = 8, string topic = "general", CancellationToken ct = default)
    {
        var q = Privacy.Redact(query);
        var body = new Dictionary<string, object>
        {
            ["query"] = q.Length > 400 ? q[..400] : q,
            ["max_results"] = Math.Clamp(maxResults, 1, 20),
            ["topic"] = topic,
            ["search_depth"] = "advanced",
            ["include_published_date"] = true,
        };
        if (topic == "general") body["country"] = "south africa";
        var data = await PostAsync("/search", body, ct);
        return data.TryGetProperty("results", out var results)
            ? results.EnumerateArray().Select(r => new WebResult(Str(r, "title") ?? "", Str(r, "url") ?? "", Str(r, "content") ?? "",
                Str(r, "published_date"))).Where(r => r.Url.Length > 0).ToList()
            : [];
    }

    public async Task<IReadOnlyList<WebPage>> ExtractAsync(IReadOnlyList<string> urls, string? query = null, CancellationToken ct = default)
    {
        var body = new Dictionary<string, object> { ["urls"] = urls.Take(20).ToArray(), ["format"] = "markdown", ["extract_depth"] = "basic" };
        if (!string.IsNullOrEmpty(query)) body["query"] = query;
        var data = await PostAsync("/extract", body, ct);
        var pages = new List<WebPage>();
        if (data.TryGetProperty("results", out var ok))
            pages.AddRange(ok.EnumerateArray().Select(r =>
            {
                var content = Str(r, "raw_content") ?? "";
                return new WebPage(Str(r, "url") ?? "", content.Length > 20000 ? content[..20000] : content);
            }));
        if (data.TryGetProperty("failed_results", out var failed))
            pages.AddRange(failed.EnumerateArray().Select(f => new WebPage(Str(f, "url") ?? "", "", Str(f, "error") ?? "failed")));
        return pages;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
