namespace Sae.Screening.Core.Ports;

/// <summary>Monday.com: the communication hub (ADR-15). Real client in Sae.Screening.Connectors.</summary>
public interface IMonday
{
    Task<MondayItem> GetItemAsync(string itemId, CancellationToken ct = default);
    Task<string> CommentAsync(string itemId, string body, IReadOnlyList<string>? mentionUserIds = null, CancellationToken ct = default);
    Task MoveToLaneAsync(string itemId, string lane, CancellationToken ct = default);
    Task SetLinkAsync(string itemId, string column, string url, string text, CancellationToken ct = default);
    Task<NamedFile?> GetItemFileAsync(string itemId, string column, CancellationToken ct = default);
    Task<IReadOnlyList<MondayItem>> ListItemsAsync(CancellationToken ct = default);
}

public sealed record MondayItem(string Id, string Name, string BoardId, Dictionary<string, string> Fields);
public sealed record NamedFile(string Name, byte[] Content);

/// <summary>SharePoint through Graph, Sites.Selected on the screening site (ADR-16, ADR-57).</summary>
public interface ISharePoint
{
    Task<(string Path, string Url)> CreateScreeningFolderAsync(string siteName, string siteId, CancellationToken ct = default);
    Task<string> UploadAsync(string folderPath, string fileName, byte[] content, CancellationToken ct = default);
    Task<byte[]> ReadAsync(string folderPath, string fileName, CancellationToken ct = default);
    Task<IReadOnlyList<string>> ListAsync(string folderPath, CancellationToken ct = default);
    Task<IReadOnlyList<SharePointHit>> SearchAsync(string query, int limit = 20, CancellationToken ct = default);
    Task<string> ReadTextAsync(string path, CancellationToken ct = default);
}

public sealed record SharePointHit(string Path, string Name, string? Url = null, string? Modified = null);

/// <summary>The EXCO Slack channel (ADR-33, ADR-54): the agent posts, EXCO decides in the thread.</summary>
public interface ISlack
{
    Task<Domain.SlackThread> PostFlagAsync(string text, string screeningId, CancellationToken ct = default);
    Task ReplyAsync(string threadTs, string text, CancellationToken ct = default);
    Task UploadAsync(string threadTs, string fileName, byte[] content, string comment = "", CancellationToken ct = default);
    Task<IReadOnlyList<SlackMessage>> RepliesAsync(string threadTs, CancellationToken ct = default);
    Task<string?> ScreeningForThreadAsync(string threadTs, CancellationToken ct = default);
    Task<string> UserNameAsync(string userId, CancellationToken ct = default);
}

public sealed record SlackMessage(string Ts, string? User, string Text, string? BotId = null);

/// <summary>SearchWorks, the KYC check (ADR-47, ADR-58). Searches are configured in resources/board/searchworks.yaml.</summary>
public interface ISearchWorks
{
    bool Configured { get; }
    Task<NamedFile?> CallAsync(string search, string name, string? registration = null, CancellationToken ct = default);
}

/// <summary>Web research (Tavily, ADR-56): supplementary only.</summary>
public interface IWebResearch
{
    bool Configured { get; }
    Task<IReadOnlyList<WebResult>> SearchAsync(string query, int maxResults = 8, string topic = "general", CancellationToken ct = default);
    Task<IReadOnlyList<WebPage>> ExtractAsync(IReadOnlyList<string> urls, string? query = null, CancellationToken ct = default);
}

public sealed record WebResult(string Title, string Url, string Content, string? PublishedDate = null);
public sealed record WebPage(string Url, string Content, string? Error = null);

/// <summary>Everything the workflow and the agents talk to, injected once.</summary>
public sealed record Connectors(IMonday Monday, ISharePoint SharePoint, ISlack Slack, ISearchWorks SearchWorks,
                                IWebResearch Web);
