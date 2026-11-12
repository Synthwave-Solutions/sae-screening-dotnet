using System.Net;
using System.Text.Json;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Checkpointing;
using Microsoft.Azure.Cosmos;

namespace Sae.Screening.Workflow.Storage;

/// <summary>
/// Workflow checkpoints in Cosmos DB (the platform team's choice), partitioned by screening. A screening can wait
/// days for a plan approval or an EXCO decision; the checkpoints survive restarts and redeploys.
/// Container: partition key /sessionId. Untested against Cosmos until the account exists.
/// </summary>
public sealed class CosmosCheckpointStore(Container container) : JsonCheckpointStore
{
    /// <summary>The checkpoint is stored as raw JSON text: the Cosmos SDK's default (Newtonsoft) serializer would
    /// otherwise write a System.Text.Json JsonElement as {"ValueKind":1} and lose the content.</summary>
    public sealed record Doc(string id, string sessionId, string checkpointId, string? parentId, DateTimeOffset at, string value);

    public static Doc ToDoc(string sessionId, string checkpointId, string? parentId, JsonElement value) =>
        new($"{sessionId}:{checkpointId}", sessionId, checkpointId, parentId, DateTimeOffset.UtcNow, value.GetRawText());

    public static JsonElement FromDoc(Doc d) => JsonDocument.Parse(d.value).RootElement.Clone();

    public override async ValueTask<CheckpointInfo> CreateCheckpointAsync(string sessionId, JsonElement value, CheckpointInfo? parent = null)
    {
        var info = new CheckpointInfo(sessionId, Guid.NewGuid().ToString("N"));
        await container.CreateItemAsync(ToDoc(sessionId, info.CheckpointId, parent?.CheckpointId, value), new PartitionKey(sessionId));
        return info;
    }

    public override async ValueTask<JsonElement> RetrieveCheckpointAsync(string sessionId, CheckpointInfo key)
    {
        var r = await container.ReadItemAsync<Doc>($"{sessionId}:{key.CheckpointId}", new PartitionKey(sessionId));
        return FromDoc(r.Resource);
    }

    public override async ValueTask<IEnumerable<CheckpointInfo>> RetrieveIndexAsync(string sessionId, CheckpointInfo? withParent = null)
    {
        var q = new QueryDefinition("SELECT c.checkpointId, c.parentId FROM c WHERE c.sessionId = @s ORDER BY c.at")
            .WithParameter("@s", sessionId);
        var list = new List<CheckpointInfo>();
        using var it = container.GetItemQueryIterator<JsonElement>(q, requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey(sessionId) });
        while (it.HasMoreResults)
            foreach (var e in await it.ReadNextAsync())
            {
                var parent = e.TryGetProperty("parentId", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                if (withParent is null || parent == withParent.CheckpointId)
                    list.Add(new CheckpointInfo(sessionId, e.GetProperty("checkpointId").GetString()!));
            }
        return list;
    }
}

/// <summary>The screening index in Cosmos DB (container partitioned by /id).</summary>
public sealed class CosmosScreeningIndex(Container container) : IScreeningIndex
{
    private sealed record Doc(string id, ScreeningStatus status);

    public async Task<ScreeningStatus?> GetAsync(string itemId, CancellationToken ct = default)
    {
        try { return (await container.ReadItemAsync<Doc>(itemId, new PartitionKey(itemId), cancellationToken: ct)).Resource.status; }
        catch (CosmosException e) when (e.StatusCode == HttpStatusCode.NotFound) { return null; }
    }

    public Task SetAsync(ScreeningStatus s, CancellationToken ct = default) =>
        container.UpsertItemAsync(new Doc(s.ItemId, s), new PartitionKey(s.ItemId), cancellationToken: ct);

    public async Task<IReadOnlyList<ScreeningStatus>> WaitingAsync(string kind, CancellationToken ct = default)
    {
        var q = new QueryDefinition("SELECT * FROM c WHERE c.status.WaitingFor = @k").WithParameter("@k", kind);
        var list = new List<ScreeningStatus>();
        using var it = container.GetItemQueryIterator<Doc>(q);
        while (it.HasMoreResults) list.AddRange((await it.ReadNextAsync(ct)).Select(d => d.status));
        return list;
    }
}
