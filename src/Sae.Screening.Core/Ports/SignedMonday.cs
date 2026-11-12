using Sae.Screening.Core.Domain;

namespace Sae.Screening.Core.Ports;

/// <summary>Signs every comment the agent posts (see <see cref="AgentText"/>), so its own comments are never read as answers.</summary>
public sealed class SignedMonday(IMonday inner) : IMonday
{
    public static Connectors Wrap(Connectors c) => c.Monday is SignedMonday ? c : c with { Monday = new SignedMonday(c.Monday) };

    public Task<MondayItem> GetItemAsync(string itemId, CancellationToken ct = default) => inner.GetItemAsync(itemId, ct);
    public Task<string> CommentAsync(string itemId, string body, IReadOnlyList<string>? mentionUserIds = null, CancellationToken ct = default) =>
        inner.CommentAsync(itemId, AgentText.Sign(body), mentionUserIds, ct);
    public Task MoveToLaneAsync(string itemId, string lane, CancellationToken ct = default) => inner.MoveToLaneAsync(itemId, lane, ct);
    public Task SetLinkAsync(string itemId, string column, string url, string text, CancellationToken ct = default) => inner.SetLinkAsync(itemId, column, url, text, ct);
    public Task<NamedFile?> GetItemFileAsync(string itemId, string column, CancellationToken ct = default) => inner.GetItemFileAsync(itemId, column, ct);
    public Task<IReadOnlyList<MondayItem>> ListItemsAsync(CancellationToken ct = default) => inner.ListItemsAsync(ct);
}
