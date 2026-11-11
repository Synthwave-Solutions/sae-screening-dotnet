using System.Text.Json;
using Microsoft.Extensions.AI;

namespace Sae.Screening.Core.Llm;

/// <summary>
/// The model, behind one small interface. The implementation wraps any Microsoft.Extensions.AI IChatClient:
/// Claude through Microsoft Foundry (Anthropic.Foundry), or Azure OpenAI as the fallback (ADR-45). Without a
/// model configured every agent still runs on its deterministic rules, which is how the tests and demo run.
/// </summary>
public interface ILlm
{
    bool IsConfigured { get; }
    Task<string> CompleteAsync(string system, string user, CancellationToken ct = default);
    Task<T> ParseAsync<T>(string system, string user, CancellationToken ct = default);
    /// <summary>An agent loop with tools: the model calls them, we run them, until it answers.</summary>
    Task<ToolRun> RunToolsAsync(string system, string user, IReadOnlyList<AIFunction> tools, CancellationToken ct = default);
}

public sealed record ToolCall(string Tool, string Input, string Output);
public sealed record ToolRun(string Text, IReadOnlyList<ToolCall> Calls);

public sealed class NoLlm : ILlm
{
    public bool IsConfigured => false;
    public Task<string> CompleteAsync(string s, string u, CancellationToken ct = default) => throw new InvalidOperationException("no model configured");
    public Task<T> ParseAsync<T>(string s, string u, CancellationToken ct = default) => throw new InvalidOperationException("no model configured");
    public Task<ToolRun> RunToolsAsync(string s, string u, IReadOnlyList<AIFunction> t, CancellationToken ct = default) => throw new InvalidOperationException("no model configured");
}

public sealed class ChatClientLlm(IChatClient client, int maxToolRounds = 12) : ILlm
{
    public bool IsConfigured => true;

    public async Task<string> CompleteAsync(string system, string user, CancellationToken ct = default)
    {
        var r = await client.GetResponseAsync([new(ChatRole.System, system), new(ChatRole.User, user)], cancellationToken: ct);
        return r.Text;
    }

    public async Task<T> ParseAsync<T>(string system, string user, CancellationToken ct = default)
    {
        var r = await client.GetResponseAsync<T>([new(ChatRole.System, system), new(ChatRole.User, user)], cancellationToken: ct);
        return r.Result;
    }

    public async Task<ToolRun> RunToolsAsync(string system, string user, IReadOnlyList<AIFunction> tools, CancellationToken ct = default)
    {
        var calls = new List<ToolCall>();
        var logged = tools.Select(t => (AITool)new LoggingFunction(t, calls)).ToList();
        using var invoking = new FunctionInvokingChatClient(client) { MaximumIterationsPerRequest = maxToolRounds };
        var r = await invoking.GetResponseAsync([new(ChatRole.System, system), new(ChatRole.User, user)],
            new ChatOptions { Tools = logged }, ct);
        return new ToolRun(r.Text, calls);
    }

    /// <summary>Records every tool call (name, input, output) for the sources and the audit log.</summary>
    private sealed class LoggingFunction(AIFunction inner, List<ToolCall> log) : DelegatingAIFunction(inner)
    {
        protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken ct)
        {
            var result = await base.InvokeCoreAsync(arguments, ct);
            var output = result is string s ? s : JsonSerializer.Serialize(result);
            lock (log) log.Add(new ToolCall(Name, JsonSerializer.Serialize(arguments), output.Length > 4000 ? output[..4000] : output));
            return result;
        }
    }
}
