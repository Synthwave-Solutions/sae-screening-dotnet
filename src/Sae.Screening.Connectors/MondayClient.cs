using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sae.Screening.Core.Config;
using Sae.Screening.Core.Ports;

namespace Sae.Screening.Connectors;

/// <summary>Monday.com GraphQL: read the item, comment and tag, move the card, set links, files, list the board.</summary>
public sealed class MondayClient(HttpClient http, ScreeningOptions options, MondayOAuth oauth) : IMonday
{
    public sealed class MondayException(string message) : Exception(message);

    public async Task<JsonElement> GqlAsync(string query, object? variables = null, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, options.MondayApiUrl)
        {
            Content = JsonContent.Create(new { query, variables = variables ?? new { } }),
        };
        // Monday expects the raw token in Authorization, without a scheme.
        req.Headers.TryAddWithoutValidation("Authorization", await oauth.AccessTokenAsync(ct));
        req.Headers.Add("API-Version", options.MondayApiVersion);
        using var r = await http.SendAsync(req, ct);
        r.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        if (doc.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
            throw new MondayException(errors.GetRawText());
        return doc.RootElement.GetProperty("data").Clone();
    }

    /// <summary>People columns become the first person id (for mentions), files the first file name, else the text.</summary>
    public static string Field(JsonElement cv)
    {
        var text = cv.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
        if (cv.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(v.GetString()))
        {
            try
            {
                var value = JsonNode.Parse(v.GetString()!);
                if (value?["personsAndTeams"] is JsonArray people && people.Count > 0) return people[0]!["id"]!.ToString();
                if (value?["files"] is JsonArray files && files.Count > 0) return files[0]!["name"]?.ToString() ?? text;
            }
            catch (JsonException) { }
        }
        return text;
    }

    private static Dictionary<string, string> Fields(JsonElement item) =>
        item.GetProperty("column_values").EnumerateArray().ToDictionary(cv => cv.GetProperty("id").GetString()!, Field);

    public async Task<MondayItem> GetItemAsync(string itemId, CancellationToken ct = default)
    {
        var data = await GqlAsync("query ($id: [ID!]) { items(ids: $id) { id name board { id } column_values { id text value } } }",
            new { id = new[] { itemId } }, ct);
        var item = data.GetProperty("items")[0];
        return new MondayItem(item.GetProperty("id").GetString()!, item.GetProperty("name").GetString() ?? "",
            item.GetProperty("board").GetProperty("id").GetString() ?? "", Fields(item));
    }

    public async Task<string> CommentAsync(string itemId, string body, IReadOnlyList<string>? mentionUserIds = null, CancellationToken ct = default)
    {
        // only numeric user ids can be mentioned; anything else (a text value, an empty people column) is skipped
        var mentions = (mentionUserIds ?? []).Select(u => long.TryParse(u, out var id) ? id : (long?)null)
            .Where(id => id is not null).Distinct().Select(id => new { id = id!.Value, type = "User" }).ToArray();
        var data = await GqlAsync("mutation ($item: ID!, $body: String!, $mentions: [UpdateMention]) " +
                                  "{ create_update(item_id: $item, body: $body, mentions_list: $mentions) { id } }",
            new { item = itemId, body, mentions = mentions.Length > 0 ? mentions : null }, ct);
        return data.GetProperty("create_update").GetProperty("id").GetString()!;
    }

    public Task MoveToLaneAsync(string itemId, string lane, CancellationToken ct = default) =>
        GqlAsync("mutation ($board: ID!, $item: ID!, $col: String!, $val: String!) " +
                 "{ change_simple_column_value(board_id: $board, item_id: $item, column_id: $col, value: $val) { id } }",
            new { board = options.MondayBoardId, item = itemId, col = options.MondayStageColumnId, val = lane }, ct);

    public Task SetLinkAsync(string itemId, string column, string url, string text, CancellationToken ct = default) =>
        GqlAsync("mutation ($board: ID!, $item: ID!, $col: String!, $val: JSON!) " +
                 "{ change_column_value(board_id: $board, item_id: $item, column_id: $col, value: $val) { id } }",
            new { board = options.MondayBoardId, item = itemId, col = column, val = JsonSerializer.Serialize(new { url, text }) }, ct);

    /// <summary>The first file in a file column (the KML or shapefile of the request).</summary>
    public async Task<NamedFile?> GetItemFileAsync(string itemId, string column, CancellationToken ct = default)
    {
        var data = await GqlAsync("query ($id: [ID!], $col: [String!]) { items(ids: $id) { column_values(ids: $col) { value } } }",
            new { id = new[] { itemId }, col = new[] { column } }, ct);
        var cvs = data.GetProperty("items")[0].GetProperty("column_values");
        if (cvs.GetArrayLength() == 0 || cvs[0].GetProperty("value").ValueKind != JsonValueKind.String) return null;
        var files = JsonNode.Parse(cvs[0].GetProperty("value").GetString()!)?["files"] as JsonArray;
        if (files is null || files.Count == 0) return null;
        var assetId = files[0]!["assetId"]!.ToString();
        var asset = (await GqlAsync("query ($ids: [ID!]!) { assets(ids: $ids) { name public_url } }", new { ids = new[] { assetId } }, ct))
            .GetProperty("assets")[0];
        var bytes = await http.GetByteArrayAsync(asset.GetProperty("public_url").GetString(), ct);
        return new NamedFile(asset.GetProperty("name").GetString() ?? "file", bytes);
    }

    public async Task<IReadOnlyList<MondayItem>> ListItemsAsync(CancellationToken ct = default)
    {
        const string query = "query ($board: [ID!], $cursor: String) { boards(ids: $board) { items_page(limit: 100, cursor: $cursor) " +
                             "{ cursor items { id name column_values { id text value } } } } }";
        var items = new List<MondayItem>();
        string? cursor = null;
        do
        {
            var page = (await GqlAsync(query, new { board = new[] { options.MondayBoardId }, cursor }, ct))
                .GetProperty("boards")[0].GetProperty("items_page");
            foreach (var item in page.GetProperty("items").EnumerateArray())
                items.Add(new MondayItem(item.GetProperty("id").GetString()!, item.GetProperty("name").GetString() ?? "",
                    options.MondayBoardId, Fields(item)));
            cursor = page.TryGetProperty("cursor", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
        } while (!string.IsNullOrEmpty(cursor) && items.Count < 2000);
        return items;
    }
}
