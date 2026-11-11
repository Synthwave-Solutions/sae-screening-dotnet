using Microsoft.Extensions.AI;
using Sae.Screening.Core.Llm;

namespace Sae.Screening.Compliance.Tests;

/// <summary>A model stand-in: structured answers by type, text answers, and a scripted tool run.</summary>
public sealed class FakeLlm : ILlm
{
    public bool IsConfigured => true;
    public Dictionary<Type, object> Parsed { get; } = new();
    public string Completion { get; set; } = "reasons";
    public Func<string, IReadOnlyList<AIFunction>, Task<ToolRun>>? Tools { get; set; }
    public List<string> ToolPrompts { get; } = [];

    public Task<string> CompleteAsync(string system, string user, CancellationToken ct = default) => Task.FromResult(Completion);

    public Task<T> ParseAsync<T>(string system, string user, CancellationToken ct = default) =>
        Task.FromResult(Parsed.TryGetValue(typeof(T), out var v) ? (T)v : Activator.CreateInstance<T>());

    public async Task<ToolRun> RunToolsAsync(string system, string user, IReadOnlyList<AIFunction> tools, CancellationToken ct = default)
    {
        ToolPrompts.Add(user);
        return Tools is null ? new ToolRun("", []) : await Tools(user, tools);
    }
}
