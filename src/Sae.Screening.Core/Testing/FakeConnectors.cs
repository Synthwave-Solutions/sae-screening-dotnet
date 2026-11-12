using Sae.Screening.Core.Domain;
using Sae.Screening.Core.Documents;
using Sae.Screening.Core.Ports;

namespace Sae.Screening.Core.Testing;

/// <summary>
/// In-memory stand-ins for Monday, SharePoint, Slack, SearchWorks and the web. The whole workflow runs end to end
/// locally and in tests, and every call is recorded so tests can assert on what the agent did.
/// </summary>
public sealed class FakeWorld : IMonday, ISharePoint, ISlack, ISearchWorks, IWebResearch
{
    public Dictionary<string, MondayItem> Items { get; } = new();
    public Dictionary<string, Dictionary<string, NamedFile>> ItemFiles { get; } = new();
    public List<(string ItemId, string Body, IReadOnlyList<string> Mentions)> Comments { get; } = [];
    public Dictionary<string, string> LanesByItem { get; } = new();
    public Dictionary<string, Dictionary<string, (string Url, string Text)>> Links { get; } = new();
    public Dictionary<string, byte[]> Files { get; } = new();
    public List<(string Kind, string Ts, string Text, string? ScreeningId)> SlackLog { get; } = [];
    public Dictionary<string, List<SlackMessage>> SlackThreads { get; } = new();
    public bool SlackDown { get; set; }
    /// <summary>Uploads whose path contains this text fail (a SharePoint outage), until cleared.</summary>
    public string? FailUploadsContaining { get; set; }
    /// <summary>Slack thread timestamps whose replies cannot be read.</summary>
    public HashSet<string> BrokenThreads { get; } = [];
    public Dictionary<string, NamedFile> SearchWorksResults { get; } = new(); // "search:registration" or registration
    public Dictionary<string, List<WebResult>> Web { get; } = new(); // keyword -> results
    public Dictionary<string, string> WebPages { get; } = new();

    public Connectors AsConnectors() => new(this, this, this, this, this);

    // Monday
    public Task<MondayItem> GetItemAsync(string itemId, CancellationToken ct = default) => Task.FromResult(Items[itemId]);
    public Task<string> CommentAsync(string itemId, string body, IReadOnlyList<string>? mentions = null, CancellationToken ct = default)
    { Comments.Add((itemId, body, mentions ?? [])); return Task.FromResult($"c{Comments.Count}"); }
    public Task MoveToLaneAsync(string itemId, string lane, CancellationToken ct = default) { LanesByItem[itemId] = lane; return Task.CompletedTask; }
    public Task SetLinkAsync(string itemId, string column, string url, string text, CancellationToken ct = default)
    {
        if (!Links.TryGetValue(itemId, out var d)) Links[itemId] = d = new();
        d[column] = (url, text);
        return Task.CompletedTask;
    }
    public Task<NamedFile?> GetItemFileAsync(string itemId, string column, CancellationToken ct = default) =>
        Task.FromResult(ItemFiles.TryGetValue(itemId, out var d) && d.TryGetValue(column, out var f) ? f : null);
    public Task<IReadOnlyList<MondayItem>> ListItemsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MondayItem>>(Items.Values.ToList());

    // SharePoint
    public Task<(string Path, string Url)> CreateScreeningFolderAsync(string siteName, string siteId, CancellationToken ct = default)
    {
        var path = $"Environmental Screenings/{SharePointPaths.SafeName($"{siteName} {siteId}".Trim())}";
        return Task.FromResult((path, $"https://sharepoint.local/{path}"));
    }
    public Task<string> UploadAsync(string folderPath, string fileName, byte[] content, CancellationToken ct = default)
    {
        if (FailUploadsContaining is { } f && $"{folderPath}/{fileName}".Contains(f)) throw new HttpRequestException("SharePoint 503");
        var key = $"{SharePointPaths.Checked(folderPath)}/{SharePointPaths.SafeName(fileName)}";
        Files[key] = content; return Task.FromResult($"https://sharepoint.local/{key}");
    }
    public Task<byte[]> ReadAsync(string folderPath, string fileName, CancellationToken ct = default) =>
        Files.TryGetValue($"{folderPath}/{fileName}", out var b) ? Task.FromResult(b) : throw new FileNotFoundException($"{folderPath}/{fileName}");
    public Task<IReadOnlyList<string>> ListAsync(string folderPath, CancellationToken ct = default)
    {
        var prefix = folderPath.TrimEnd('/') + "/";
        return Task.FromResult<IReadOnlyList<string>>(Files.Keys.Where(k => k.StartsWith(prefix) && !k[prefix.Length..].Contains('/'))
            .Select(k => k[prefix.Length..]).OrderBy(x => x).ToList());
    }
    public Task<IReadOnlyList<SharePointHit>> SearchAsync(string query, int limit = 20, CancellationToken ct = default)
    {
        var q = query.ToLowerInvariant();
        return Task.FromResult<IReadOnlyList<SharePointHit>>(Files.Where(kv => kv.Key.ToLowerInvariant().Contains(q)
                || System.Text.Encoding.UTF8.GetString(kv.Value.Take(5000).ToArray()).ToLowerInvariant().Contains(q))
            .Take(limit).Select(kv => new SharePointHit(kv.Key, kv.Key.Split('/').Last())).ToList());
    }
    public Task<string> ReadTextAsync(string path, CancellationToken ct = default) =>
        Task.FromResult(TextExtract.ToText(Files[path], path.Split('/').Last()));

    // Slack
    public Task<SlackThread> PostFlagAsync(string text, string screeningId, CancellationToken ct = default)
    {
        if (SlackDown) throw new HttpRequestException("slack down");
        var ts = $"{1700000000 + SlackLog.Count}.000100";
        SlackLog.Add(("flag", ts, text, screeningId));
        SlackThreads.TryAdd(ts, []);
        return Task.FromResult(new SlackThread("CEXCO", ts, $"https://slack.local/archives/CEXCO/p{ts.Replace(".", "")}"));
    }
    public Task ReplyAsync(string threadTs, string text, CancellationToken ct = default) { SlackLog.Add(("reply", threadTs, text, null)); return Task.CompletedTask; }
    public Task UploadAsync(string threadTs, string fileName, byte[] content, string comment = "", CancellationToken ct = default)
    { SlackLog.Add(("file", threadTs, fileName, null)); return Task.CompletedTask; }
    public Task<IReadOnlyList<SlackMessage>> RepliesAsync(string threadTs, CancellationToken ct = default) =>
        BrokenThreads.Contains(threadTs) ? throw new HttpRequestException("thread_not_found") : Task.FromResult<IReadOnlyList<SlackMessage>>(SlackThreads.TryGetValue(threadTs, out var l) ? l.ToList() : []);
    public Task<string?> ScreeningForThreadAsync(string threadTs, CancellationToken ct = default) =>
        Task.FromResult(SlackLog.FirstOrDefault(m => m.Kind == "flag" && m.Ts == threadTs).ScreeningId);
    public Task<string> UserNameAsync(string userId, CancellationToken ct = default) =>
        Task.FromResult(userId == "U_EXCO" ? "EXCO member" : userId);

    // SearchWorks
    bool ISearchWorks.Configured => SearchWorksResults.Count > 0;
    public Task<NamedFile?> CallAsync(string search, string name, string? registration = null, CancellationToken ct = default) =>
        Task.FromResult(SearchWorksResults.TryGetValue($"{search}:{registration ?? name}", out var f) ? f
            : search == "company_report" && SearchWorksResults.TryGetValue(registration ?? name, out var g) ? g : null);

    // Web
    bool IWebResearch.Configured => true;
    public Task<IReadOnlyList<WebResult>> SearchAsync(string query, int maxResults = 8, string topic = "general", CancellationToken ct = default)
    {
        var q = query.ToLowerInvariant();
        return Task.FromResult<IReadOnlyList<WebResult>>(Web.Where(kv => q.Contains(kv.Key.ToLowerInvariant()))
            .SelectMany(kv => kv.Value).Take(maxResults).ToList());
    }
    public Task<IReadOnlyList<WebPage>> ExtractAsync(IReadOnlyList<string> urls, string? query = null, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<WebPage>>(urls.Select(u => new WebPage(u, WebPages.GetValueOrDefault(u, ""))).ToList());
}
