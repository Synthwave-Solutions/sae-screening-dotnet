using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sae.Screening.Core.Config;
using Sae.Screening.Core.Domain;
using Sae.Screening.Core.Ports;

namespace Sae.Screening.Connectors;

/// <summary>
/// Slack Web API for the EXCO channel (ADR-33): post a flag with the check document, read the thread.
/// The Slack app is the agent's own (ADR-38); manifest in resources/board/slack-app-manifest.yaml.
/// Each flag carries message metadata with the screening id, so a reply in the thread finds its screening.
/// </summary>
public sealed class SlackClient(HttpClient http, ScreeningOptions options, ISecrets secrets) : ISlack
{
    public const string Api = "https://slack.com/api";
    public const string EventType = "sae_screening_flag";

    public sealed class SlackException(string message) : Exception(message);

    private string Channel => options.SlackExcoChannelId;

    private async Task<JsonElement> CallAsync(string method, object? json = null, IDictionary<string, string>? query = null, CancellationToken ct = default)
    {
        var url = $"{Api}/{method}";
        if (query is { Count: > 0 }) url += "?" + string.Join('&', query.Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value)}"));
        using var req = new HttpRequestMessage(json is null ? HttpMethod.Get : HttpMethod.Post, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secrets.Get("slack-bot-token"));
        if (json is not null) req.Content = JsonContent.Create(json);
        using var r = await http.SendAsync(req, ct);
        r.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        if (!doc.RootElement.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
            throw new SlackException($"{method}: {(doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() : "unknown")}");
        return doc.RootElement.Clone();
    }

    public async Task<SlackThread> PostFlagAsync(string text, string screeningId, CancellationToken ct = default)
    {
        var msg = await CallAsync("chat.postMessage", new
        {
            channel = Channel,
            text,
            unfurl_links = false,
            metadata = new { event_type = EventType, event_payload = new { screening_id = screeningId } },
        }, ct: ct);
        var channel = msg.GetProperty("channel").GetString()!;
        var ts = msg.GetProperty("ts").GetString()!;
        var link = await CallAsync("chat.getPermalink", query: new Dictionary<string, string> { ["channel"] = channel, ["message_ts"] = ts }, ct: ct);
        return new SlackThread(channel, ts, link.GetProperty("permalink").GetString() ?? "");
    }

    public Task ReplyAsync(string threadTs, string text, CancellationToken ct = default) =>
        CallAsync("chat.postMessage", new { channel = Channel, text, thread_ts = threadTs }, ct: ct);

    /// <summary>Files go up in three steps (files.upload is retired): get a URL, send the bytes, complete into the thread.</summary>
    public async Task UploadAsync(string threadTs, string fileName, byte[] content, string comment = "", CancellationToken ct = default)
    {
        var got = await CallAsync("files.getUploadURLExternal",
            query: new Dictionary<string, string> { ["filename"] = fileName, ["length"] = content.Length.ToString() }, ct: ct);
        using (var up = await http.PostAsync(got.GetProperty("upload_url").GetString(), new ByteArrayContent(content), ct))
            up.EnsureSuccessStatusCode();
        var body = new Dictionary<string, object>
        {
            ["files"] = new[] { new { id = got.GetProperty("file_id").GetString(), title = fileName } },
            ["channel_id"] = Channel,
            ["thread_ts"] = threadTs,
        };
        if (!string.IsNullOrEmpty(comment)) body["initial_comment"] = comment;
        await CallAsync("files.completeUploadExternal", body, ct: ct);
    }

    public async Task<IReadOnlyList<SlackMessage>> RepliesAsync(string threadTs, CancellationToken ct = default)
    {
        var r = await CallAsync("conversations.replies", query: new Dictionary<string, string>
        { ["channel"] = Channel, ["ts"] = threadTs, ["include_all_metadata"] = "true", ["limit"] = "200" }, ct: ct);
        return r.TryGetProperty("messages", out var ms)
            ? ms.EnumerateArray().Select(m => new SlackMessage(Str(m, "ts") ?? "", Str(m, "user"), Str(m, "text") ?? "", Str(m, "bot_id"))).ToList()
            : [];
    }

    public async Task<string?> ScreeningForThreadAsync(string threadTs, CancellationToken ct = default)
    {
        var r = await CallAsync("conversations.replies", query: new Dictionary<string, string>
        { ["channel"] = Channel, ["ts"] = threadTs, ["limit"] = "1", ["include_all_metadata"] = "true" }, ct: ct);
        if (!r.TryGetProperty("messages", out var ms) || ms.GetArrayLength() == 0) return null;
        if (!ms[0].TryGetProperty("metadata", out var meta) || Str(meta, "event_type") != EventType) return null;
        return meta.GetProperty("event_payload").GetProperty("screening_id").ToString();
    }

    public async Task<string> UserNameAsync(string userId, CancellationToken ct = default)
    {
        try
        {
            var u = (await CallAsync("users.info", query: new Dictionary<string, string> { ["user"] = userId }, ct: ct)).GetProperty("user");
            return Str(u, "real_name") is { Length: > 0 } rn ? rn : Str(u, "name") ?? userId;
        }
        catch (Exception e) when (e is SlackException or HttpRequestException) { return userId; }
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>Slack request signing: v0 HMAC-SHA256 over "v0:{timestamp}:{body}", within five minutes.</summary>
public static class SlackSignature
{
    public static bool Verify(string signingSecret, string? timestamp, string? signature, byte[] body, DateTimeOffset? now = null)
    {
        if (string.IsNullOrEmpty(signingSecret) || !long.TryParse(timestamp, out var ts)) return false;
        if (Math.Abs((now ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds() - ts) > 300) return false;
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(signingSecret));
        var expected = "v0=" + Convert.ToHexString(hmac.ComputeHash([.. Encoding.UTF8.GetBytes($"v0:{timestamp}:"), .. body])).ToLowerInvariant();
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(signature ?? ""));
    }

    public static string Sign(string signingSecret, string timestamp, byte[] body)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(signingSecret));
        return "v0=" + Convert.ToHexString(hmac.ComputeHash([.. Encoding.UTF8.GetBytes($"v0:{timestamp}:"), .. body])).ToLowerInvariant();
    }
}
