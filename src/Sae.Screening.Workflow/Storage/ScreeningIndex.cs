using System.Collections.Concurrent;
using System.Text.Json;

namespace Sae.Screening.Workflow.Storage;

/// <summary>What each screening waits on, so a webhook knows whether a comment or a Slack reply answers it.</summary>
public sealed record ScreeningStatus(string ItemId, string? WaitingFor, string Detail, bool Finished, string? Outcome,
                                     DateTimeOffset UpdatedAt, string? Error = null, IReadOnlyList<string>? Allowed = null,
                                     string? LastIssue = null, DateTimeOffset? WaitingSince = null);

public interface IScreeningIndex
{
    Task<ScreeningStatus?> GetAsync(string itemId, CancellationToken ct = default);
    Task SetAsync(ScreeningStatus status, CancellationToken ct = default);
    Task<IReadOnlyList<ScreeningStatus>> WaitingAsync(string kind, CancellationToken ct = default);
}

public sealed class MemoryScreeningIndex : IScreeningIndex
{
    private readonly ConcurrentDictionary<string, ScreeningStatus> _d = new();
    public Task<ScreeningStatus?> GetAsync(string itemId, CancellationToken ct = default) => Task.FromResult(_d.GetValueOrDefault(itemId));
    public Task SetAsync(ScreeningStatus s, CancellationToken ct = default) { _d[s.ItemId] = s; return Task.CompletedTask; }
    public Task<IReadOnlyList<ScreeningStatus>> WaitingAsync(string kind, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ScreeningStatus>>(_d.Values.Where(s => s.WaitingFor == kind).ToList());
}

/// <summary>One JSON file per screening, next to the file checkpoints. Local runs and a single replica.</summary>
public sealed class FileScreeningIndex(string directory) : IScreeningIndex
{
    private string PathFor(string id) => System.IO.Path.Combine(directory, $"status-{string.Concat(id.Where(char.IsLetterOrDigit))}.json");

    public async Task<ScreeningStatus?> GetAsync(string itemId, CancellationToken ct = default) =>
        File.Exists(PathFor(itemId)) ? JsonSerializer.Deserialize<ScreeningStatus>(await File.ReadAllTextAsync(PathFor(itemId), ct)) : null;

    public async Task SetAsync(ScreeningStatus s, CancellationToken ct = default)
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(PathFor(s.ItemId), JsonSerializer.Serialize(s), ct);
    }

    public async Task<IReadOnlyList<ScreeningStatus>> WaitingAsync(string kind, CancellationToken ct = default)
    {
        if (!Directory.Exists(directory)) return [];
        var all = new List<ScreeningStatus>();
        foreach (var f in Directory.GetFiles(directory, "status-*.json"))
            if (JsonSerializer.Deserialize<ScreeningStatus>(await File.ReadAllTextAsync(f, ct)) is { } s && s.WaitingFor == kind) all.Add(s);
        return all;
    }
}
