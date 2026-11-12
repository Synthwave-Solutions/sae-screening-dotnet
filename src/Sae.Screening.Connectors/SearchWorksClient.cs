using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Sae.Screening.Core;
using Sae.Screening.Core.Config;
using Sae.Screening.Core.Ports;

namespace Sae.Screening.Connectors;

/// <summary>
/// SearchWorks, the organisation's KYC tool (ADR-47: SearchWorks is the KYC check; ADR-58).
/// Searches, paths and auth come from resources/board/searchworks.yaml, filled in from SearchWorks'
/// documentation. Until SearchWorks signs off on the agent's access (ADR-42) SearchWorksApiUrl stays empty,
/// nothing is called, and the rep drops the SearchWorks PDF in the screening's 04 Compliance folder.
/// </summary>
public sealed class SearchWorksClient(HttpClient http, ScreeningOptions options, ISecrets secrets, SearchWorksConfig? config = null)
    : ISearchWorks
{
    private readonly SearchWorksConfig _config = config ?? Resources.Yaml<SearchWorksConfig>("board", "searchworks.yaml");
    private (string Token, DateTimeOffset Expires)? _token;

    public bool Configured => !string.IsNullOrEmpty(options.SearchWorksApiUrl);

    public async Task<NamedFile?> CallAsync(string search, string name, string? registration = null, CancellationToken ct = default)
    {
        if (!Configured) return null;
        if (!_config.Searches.TryGetValue(search, out var spec)) throw new ArgumentException($"unknown SearchWorks search {search}");
        var values = new Dictionary<string, string> { ["name"] = name, ["registration"] = registration ?? "" };
        var url = options.SearchWorksApiUrl.TrimEnd('/') + spec.Path;
        if (spec.Params is { Count: > 0 })
            url += "?" + string.Join('&', spec.Params.Select(kv => $"{kv.Key}={Uri.EscapeDataString(Fill(kv.Value, values))}"));
        using var req = new HttpRequestMessage(new HttpMethod(spec.Method ?? "GET"), url);
        await AuthorizeAsync(req, ct);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(spec.Returns == "pdf" ? "application/pdf" : "application/json"));
        if (spec.Body is { Count: > 0 })
            req.Content = JsonContent.Create(spec.Body.ToDictionary(kv => kv.Key, kv => Fill(kv.Value, values)));
        using var r = await http.SendAsync(req, ct);
        if (r.StatusCode == HttpStatusCode.NotFound) return null;
        r.EnsureSuccessStatusCode();
        var safe = new string((registration is { Length: > 0 } ? registration : name).Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());
        if (safe.Length > 40) safe = safe[..40];
        var isPdf = r.Content.Headers.ContentType?.MediaType == "application/pdf";
        var bytes = await r.Content.ReadAsByteArrayAsync(ct);
        if (!isPdf) // pretty-print JSON so the document in the folder can be read by a person too
        {
            using var doc = JsonDocument.Parse(bytes);
            bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true }));
        }
        return new NamedFile($"SearchWorks {search.Replace('_', ' ')} {safe}.{(isPdf ? "pdf" : "json")}", bytes);
    }

    private static string Fill(string template, Dictionary<string, string> values) =>
        values.Aggregate(template, (s, kv) => s.Replace("{" + kv.Key + "}", kv.Value));

    private async Task AuthorizeAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var auth = _config.Auth;
        switch (auth.Type)
        {
            case "header":
                req.Headers.TryAddWithoutValidation(auth.Header ?? "x-api-key", secrets.Get("searchworks-api-key"));
                break;
            case "bearer":
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secrets.Get("searchworks-api-key"));
                break;
            case "oauth_client_credentials":
                if (_token is null || _token.Value.Expires < DateTimeOffset.UtcNow)
                {
                    var form = new Dictionary<string, string>
                    {
                        ["grant_type"] = "client_credentials",
                        ["client_id"] = options.SearchWorksClientId,
                        ["client_secret"] = secrets.Get("searchworks-api-key"),
                    };
                    if (!string.IsNullOrEmpty(auth.Scope)) form["scope"] = auth.Scope;
                    using var tr = await http.PostAsync(auth.TokenUrl, new FormUrlEncodedContent(form), ct);
                    tr.EnsureSuccessStatusCode();
                    using var body = JsonDocument.Parse(await tr.Content.ReadAsStringAsync(ct));
                    var exp = body.RootElement.TryGetProperty("expires_in", out var e) ? e.GetDouble() : 3600;
                    _token = (body.RootElement.GetProperty("access_token").GetString()!, DateTimeOffset.UtcNow.AddSeconds(exp - 60));
                }
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token.Value.Token);
                break;
            default:
                throw new InvalidOperationException($"unknown SearchWorks auth type {auth.Type}");
        }
    }
}

public sealed class SearchWorksConfig
{
    public SearchWorksAuth Auth { get; set; } = new();
    public Dictionary<string, SearchWorksSearch> Searches { get; set; } = new();
}

public sealed class SearchWorksAuth
{
    public string Type { get; set; } = "header";
    public string? Header { get; set; }
    public string? TokenUrl { get; set; }
    public string? Scope { get; set; }
}

public sealed class SearchWorksSearch
{
    public string? Method { get; set; }
    public string Path { get; set; } = "";
    public Dictionary<string, string>? Body { get; set; }
    public Dictionary<string, string>? Params { get; set; }
    public string Returns { get; set; } = "json";
}
