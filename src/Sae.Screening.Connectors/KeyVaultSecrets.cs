using System.Collections.Concurrent;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Sae.Screening.Core.Config;

namespace Sae.Screening.Connectors;

/// <summary>
/// Secrets by Key Vault name (monday-client-secret, slack-bot-token, ...). The environment variable with the same
/// name in upper case with underscores wins (local runs); otherwise Key Vault through the managed identity.
/// </summary>
public sealed class KeyVaultSecrets(ScreeningOptions options, SecretClient? client = null) : ISecrets
{
    private readonly ConcurrentDictionary<string, string?> _cache = new();
    private readonly SecretClient? _client = client ?? (string.IsNullOrEmpty(options.KeyVaultUrl) ? null
        : new SecretClient(new Uri(options.KeyVaultUrl), new DefaultAzureCredential()));

    public string? TryGet(string name) => _cache.GetOrAdd(name, Load);

    public string Get(string name) => TryGet(name) ?? throw new InvalidOperationException($"secret {name} is not set");

    private string? Load(string name)
    {
        var env = Environment.GetEnvironmentVariable(name.ToUpperInvariant().Replace('-', '_'));
        if (!string.IsNullOrEmpty(env)) return env;
        if (_client is null) return null;
        try { return _client.GetSecret(name).Value.Value; }
        catch (Azure.RequestFailedException e) when (e.Status == 404) { return null; }
    }
}
