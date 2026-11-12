using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using Sae.Screening.Core.Config;
using Sae.Screening.Core.Documents;
using Sae.Screening.Core.Ports;

namespace Sae.Screening.Connectors;

/// <summary>Reading outside the research folders the agents may use (ADR-57).</summary>
public sealed class SharePointAccessException(string message) : UnauthorizedAccessException(message);

/// <summary>
/// SharePoint through Microsoft Graph with the service principal (Sites.Selected on the screening site, ADR-16).
/// The site and paths are configuration, not code: the metadata migration will move them.
/// </summary>
public sealed class SharePointClient(HttpClient http, ScreeningOptions options, ISecrets secrets, TokenCredential? credential = null)
    : ISharePoint
{
    public const string Graph = "https://graph.microsoft.com/v1.0";
    public static readonly string[] Subfolders = ["01 Request", "02 Spatial", "03 DFFE", "04 Compliance", "05 Report"];

    private TokenCredential? _credential = credential;

    private string DriveRoot => $"{Graph}/sites/{options.SharePointSiteId}/drive/root";

    private static string Escape(string path) => string.Join('/', path.Trim('/').Split('/').Select(Uri.EscapeDataString));

    private async Task<HttpRequestMessage> RequestAsync(HttpMethod method, string url, CancellationToken ct)
    {
        _credential ??= new ClientSecretCredential(options.GraphTenantId, options.GraphClientId, secrets.Get("graph-client-secret"));
        var token = await _credential.GetTokenAsync(new TokenRequestContext(["https://graph.microsoft.com/.default"]), ct);
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return req;
    }

    private async Task<JsonElement> CreateAsync(string parentPath, string name, CancellationToken ct)
    {
        using var req = await RequestAsync(HttpMethod.Post, $"{DriveRoot}:/{Escape(parentPath)}:/children", ct);
        req.Content = JsonContent.Create(new Dictionary<string, object> { ["name"] = name, ["folder"] = new { }, ["@microsoft.graph.conflictBehavior"] = "fail" });
        using var r = await http.SendAsync(req, ct);
        if (r.StatusCode == HttpStatusCode.Conflict) // already exists: fetch it, keeps the step idempotent
        {
            using var get = await RequestAsync(HttpMethod.Get, $"{DriveRoot}:/{Escape(parentPath + "/" + name)}", ct);
            using var g = await http.SendAsync(get, ct);
            g.EnsureSuccessStatusCode();
            return JsonDocument.Parse(await g.Content.ReadAsStringAsync(ct)).RootElement.Clone();
        }
        r.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct)).RootElement.Clone();
    }

    public async Task<(string Path, string Url)> CreateScreeningFolderAsync(string siteName, string siteId, CancellationToken ct = default)
    {
        var name = SharePointPaths.SafeName($"{siteName} {siteId}".Trim());
        var basePath = options.SharePointScreeningsPath.Trim('/');
        var folder = await CreateAsync(basePath, name, ct);
        foreach (var sub in Subfolders) await CreateAsync($"{basePath}/{name}", sub, ct);
        return ($"{basePath}/{name}", folder.GetProperty("webUrl").GetString() ?? "");
    }

    /// <summary>Small files (under 4 MB). Larger files need an upload session.</summary>
    public async Task<string> UploadAsync(string folderPath, string fileName, byte[] content, CancellationToken ct = default)
    {
        var target = SharePointPaths.Checked(folderPath) + "/" + SharePointPaths.SafeName(fileName);
        using var req = await RequestAsync(HttpMethod.Put, $"{DriveRoot}:/{Escape(target)}:/content", ct);
        req.Content = new ByteArrayContent(content);
        using var r = await http.SendAsync(req, ct);
        r.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct)).RootElement.GetProperty("webUrl").GetString() ?? "";
    }

    public async Task<byte[]> ReadAsync(string folderPath, string fileName, CancellationToken ct = default)
    {
        using var req = await RequestAsync(HttpMethod.Get, $"{DriveRoot}:/{Escape(SharePointPaths.Checked(folderPath + "/" + fileName))}:/content", ct);
        using var r = await http.SendAsync(req, ct);
        if (r.StatusCode == HttpStatusCode.NotFound) throw new FileNotFoundException($"{folderPath}/{fileName}");
        r.EnsureSuccessStatusCode();
        return await r.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task<IReadOnlyList<string>> ListAsync(string folderPath, CancellationToken ct = default)
    {
        using var req = await RequestAsync(HttpMethod.Get, $"{DriveRoot}:/{Escape(folderPath)}:/children", ct);
        using var r = await http.SendAsync(req, ct);
        if (r.StatusCode == HttpStatusCode.NotFound) return [];
        r.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        return doc.RootElement.GetProperty("value").EnumerateArray().Where(i => i.TryGetProperty("file", out _))
            .Select(i => i.GetProperty("name").GetString()!).ToList();
    }

    public bool Allowed(string path)
    {
        if (!SharePointPaths.IsSafe(path)) return false; // ".." could otherwise climb out of a research root
        var p = SharePointPaths.Checked(path);
        return options.ResearchRoots.Any(r => p == r || p.StartsWith(r + "/", StringComparison.Ordinal));
    }

    /// <summary>Search file names and content in the document library, within the research folders.</summary>
    public async Task<IReadOnlyList<SharePointHit>> SearchAsync(string query, int limit = 20, CancellationToken ct = default)
    {
        var q = Uri.EscapeDataString(query.Replace("'", "''"));
        using var req = await RequestAsync(HttpMethod.Get, $"{Graph}/sites/{options.SharePointSiteId}/drive/root/search(q='{q}')?$top=50", ct);
        using var r = await http.SendAsync(req, ct);
        r.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        var hits = new List<SharePointHit>();
        foreach (var item in doc.RootElement.GetProperty("value").EnumerateArray())
        {
            if (!item.TryGetProperty("file", out _)) continue;
            var parent = item.TryGetProperty("parentReference", out var pr) && pr.TryGetProperty("path", out var pp) ? pp.GetString() ?? "" : "";
            var idx = parent.IndexOf("root:", StringComparison.Ordinal);
            var folder = (idx >= 0 ? parent[(idx + 5)..] : parent).Trim('/');
            var name = item.GetProperty("name").GetString()!;
            var path = $"{folder}/{name}".Trim('/');
            if (!Allowed(path)) continue;
            hits.Add(new SharePointHit(path, name, item.TryGetProperty("webUrl", out var u) ? u.GetString() : null,
                item.TryGetProperty("lastModifiedDateTime", out var m) ? m.GetString() : null));
            if (hits.Count >= limit) break;
        }
        return hits;
    }

    public async Task<string> ReadTextAsync(string path, CancellationToken ct = default)
    {
        if (!Allowed(path)) throw new SharePointAccessException($"{path} is outside the folders the agents may read");
        var p = path.Trim('/');
        var slash = p.LastIndexOf('/');
        var (folder, name) = slash < 0 ? ("", p) : (p[..slash], p[(slash + 1)..]);
        return TextExtract.ToText(await ReadAsync(folder, name, ct), name);
    }
}
