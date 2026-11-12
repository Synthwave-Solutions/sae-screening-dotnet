using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Azure.Cosmos;
using Sae.Screening.Core.Config;

namespace Sae.Screening.Connectors;

/// <summary>
/// Monday.com OAuth (ADR-44): the Monday app (client id, client secret, signing secret) is authorised once by a
/// person with access to the screening board, then the agent uses that token and refreshes it when Monday issues
/// a refresh token. Flow: /oauth/monday/start, the Monday consent screen, /oauth/monday/callback stores the token.
/// </summary>
public sealed class MondayOAuth(HttpClient http, ScreeningOptions options, ISecrets secrets, IMondayTokenStore store)
{
    public const string AuthorizeEndpoint = "https://auth.monday.com/oauth2/authorize";
    public const string TokenEndpoint = "https://auth.monday.com/oauth2/token";

    public string AuthorizeUrl(string redirectUri, out string state)
    {
        state = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var q = new List<string>
        {
            $"client_id={Uri.EscapeDataString(options.MondayClientId)}",
            $"redirect_uri={Uri.EscapeDataString(redirectUri)}",
            $"state={state}",
        };
        if (!string.IsNullOrWhiteSpace(options.MondayOAuthScopes)) q.Add($"scope={Uri.EscapeDataString(options.MondayOAuthScopes)}");
        return $"{AuthorizeEndpoint}?{string.Join('&', q)}";
    }

    public async Task<MondayToken> ExchangeCodeAsync(string code, string redirectUri, CancellationToken ct = default) =>
        await SaveAsync(await PostAsync(new()
        {
            ["client_id"] = options.MondayClientId,
            ["client_secret"] = secrets.Get("monday-client-secret"),
            ["code"] = code,
            ["redirect_uri"] = redirectUri,
        }, ct), null, ct);

    public async Task<MondayToken> RefreshAsync(MondayToken token, CancellationToken ct = default) =>
        await SaveAsync(await PostAsync(new()
        {
            ["client_id"] = options.MondayClientId,
            ["client_secret"] = secrets.Get("monday-client-secret"),
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = token.RefreshToken ?? "",
        }, ct), token, ct);

    /// <summary>The token for API calls: OAuth when the app is configured, a personal API token as local fallback.</summary>
    public async Task<string> AccessTokenAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(options.MondayClientId)) return secrets.Get("monday-api-key");
        var token = await store.GetAsync(ct)
            ?? throw new InvalidOperationException("Monday is not authorised yet: open /oauth/monday/start on the coordinator");
        if (token.ExpiresAt is { } exp && DateTimeOffset.UtcNow.ToUnixTimeSeconds() > exp && !string.IsNullOrEmpty(token.RefreshToken))
            token = await RefreshAsync(token, ct);
        return token.AccessToken;
    }

    private async Task<TokenResponse> PostAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        using var r = await http.PostAsync(TokenEndpoint, new FormUrlEncodedContent(form), ct);
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<TokenResponse>(ct))!;
    }

    private async Task<MondayToken> SaveAsync(TokenResponse body, MondayToken? previous, CancellationToken ct)
    {
        var token = new MondayToken(body.AccessToken, body.RefreshToken ?? previous?.RefreshToken,
            body.ExpiresIn is { } s ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() + s - 60 : null, body.Scope ?? "");
        await store.PutAsync(token, ct);
        return token;
    }

    /// <summary>App webhooks carry a JWT (HS256) signed with the app's signing secret in the Authorization header.</summary>
    public static bool VerifyWebhook(string? authorization, string signingSecret, DateTimeOffset? now = null)
    {
        if (string.IsNullOrWhiteSpace(authorization) || string.IsNullOrEmpty(signingSecret)) return false;
        var token = authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? authorization[7..].Trim() : authorization.Trim();
        var parts = token.Split('.');
        if (parts.Length != 3) return false;
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(signingSecret));
        var expected = Base64Url(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{parts[0]}.{parts[1]}")));
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(parts[2]))) return false;
        try
        {
            using var claims = JsonDocument.Parse(FromBase64Url(parts[1]));
            if (claims.RootElement.TryGetProperty("exp", out var exp) && exp.TryGetDouble(out var e))
                return (now ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds() < e;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or FormatException) { return false; }
    }

    public static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string s)
    {
        var b = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(b + new string('=', (4 - b.Length % 4) % 4));
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("expires_in")] long? ExpiresIn,
        [property: JsonPropertyName("scope")] string? Scope);
}

public sealed record MondayToken(string AccessToken, string? RefreshToken, long? ExpiresAt, string Scope);

public interface IMondayTokenStore
{
    Task<MondayToken?> GetAsync(CancellationToken ct = default);
    Task PutAsync(MondayToken token, CancellationToken ct = default);
}

/// <summary>Local runs: a file next to the app, readable by the owner only.</summary>
public sealed class FileMondayTokenStore(string path) : IMondayTokenStore
{
    public async Task<MondayToken?> GetAsync(CancellationToken ct = default) =>
        File.Exists(path) ? JsonSerializer.Deserialize<MondayToken>(await File.ReadAllTextAsync(path, ct)) : null;

    public async Task PutAsync(MondayToken token, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(token), ct);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}

/// <summary>Azure: one document in the same Cosmos DB the platform uses (id "monday").</summary>
public sealed class CosmosMondayTokenStore(Container container) : IMondayTokenStore
{
    private const string Id = "oauth-monday";

    public async Task<MondayToken?> GetAsync(CancellationToken ct = default)
    {
        try
        {
            var r = await container.ReadItemAsync<TokenDoc>(Id, new PartitionKey(Id), cancellationToken: ct);
            return r.Resource.Token;
        }
        catch (CosmosException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { return null; }
    }

    public Task PutAsync(MondayToken token, CancellationToken ct = default) =>
        container.UpsertItemAsync(new TokenDoc(Id, token), new PartitionKey(Id), cancellationToken: ct);

    // Cosmos serialises with Newtonsoft: a lower-case id property is the document id. Partition key path: /id.
    private sealed record TokenDoc(string id, MondayToken Token);
}
