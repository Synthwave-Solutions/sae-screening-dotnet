using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Checkpointing;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;
using Sae.Screening.Api;
using Sae.Screening.Connectors;
using Sae.Screening.Core.Config;
using Sae.Screening.Core.Llm;
using Sae.Screening.Core.Ports;
using Sae.Screening.Core.Testing;
using Sae.Screening.Spatial;
using Sae.Screening.Workflow;
using Sae.Screening.Workflow.Storage;
using Connectors = Sae.Screening.Core.Ports.Connectors;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;

// Connectors: the real Monday, SharePoint, Slack, SearchWorks and Tavily clients, or an in-memory world for demos.
if (cfg["Screening:ConnectorsMode"] == "fake")
{
    builder.Services.Configure<ScreeningOptions>(cfg.GetSection(ScreeningOptions.Section));
    builder.Services.AddSingleton<ISecrets, EnvironmentSecrets>();
    builder.Services.AddSingleton(new FakeWorld());
    builder.Services.AddSingleton(sp => sp.GetRequiredService<FakeWorld>().AsConnectors());
    builder.Services.AddSingleton<ILlm, NoLlm>();
}
else
{
    builder.Services.AddScreeningConnectors(cfg);
}
builder.Services.AddSingleton(sp => sp.GetRequiredService<IOptions<ScreeningOptions>>().Value);

// The screening layers on the Azure Files mount; without them the spatial step reports a stub (R-085).
if (cfg["Screening:LayersLocalPath"] is { Length: > 0 } layersPath)
    builder.Services.AddSingleton<ILayerSource>(new ShapefileLayerSource(layersPath));
builder.Services.AddSingleton<IAuditSink, ConsoleAudit>();
// The DFFE screening tool backend (public ArcGIS services). Off: the DFFE step reads the PDF in 03 DFFE only.
if (cfg.GetValue("Screening:DffeBackendEnabled", true))
    builder.Services.AddSingleton(new Sae.Screening.Dffe.DffeClient(new HttpClient { Timeout = TimeSpan.FromMinutes(3) }));
builder.Services.AddSingleton(sp => new Deps(sp.GetRequiredService<Connectors>(), sp.GetRequiredService<ScreeningOptions>(),
    sp.GetRequiredService<ILlm>(), sp.GetService<ILayerSource>(), sp.GetRequiredService<IAuditSink>(),
    sp.GetService<Sae.Screening.Dffe.DffeClient>()));
builder.Services.AddSingleton(sp => sp.GetRequiredService<Deps>().Compliance);

// Checkpoints and the screening index: Cosmos DB in Azure, files locally.
builder.Services.AddSingleton(sp =>
{
    var o = sp.GetRequiredService<ScreeningOptions>();
    if (o.CheckpointStore == "cosmos")
    {
        var cosmos = new CosmosClient(o.CosmosEndpoint, new Azure.Identity.DefaultAzureCredential(), CosmosOptions());
        return CheckpointManager.CreateJson(new CosmosCheckpointStore(cosmos.GetContainer(o.CosmosDatabase, o.CosmosContainer)));
    }
    return CheckpointManager.CreateJson(new FileSystemJsonCheckpointStore(new DirectoryInfo(o.CheckpointPath)));
});
builder.Services.AddSingleton<IScreeningIndex>(sp =>
{
    var o = sp.GetRequiredService<ScreeningOptions>();
    if (o.CheckpointStore == "cosmos")
        return new CosmosScreeningIndex(new CosmosClient(o.CosmosEndpoint, new Azure.Identity.DefaultAzureCredential(), CosmosOptions())
            .GetContainer(o.CosmosDatabase, "screenings"));
    return new FileScreeningIndex(o.CheckpointPath);
});
builder.Services.AddSingleton<ScreeningRunner>();
builder.Services.AddSingleton<BackgroundQueue>();
builder.Services.AddSingleton<IWorkQueue>(sp => sp.GetRequiredService<BackgroundQueue>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<BackgroundQueue>());
builder.Services.AddSingleton<ScreeningApi>();

var app = builder.Build();
var options = app.Services.GetRequiredService<ScreeningOptions>();
var secrets = app.Services.GetRequiredService<ISecrets>();
var demo = cfg["Screening:ConnectorsMode"] == "fake";

app.MapGet("/health", () => new { status = "ok", env = options.AppEnv, model = options.LlmProvider == "azure_openai" ? options.AzureOpenAiDeployment : options.FoundryModel });

app.MapPost("/webhooks/monday", async (HttpRequest req, ScreeningApi api, CancellationToken ct) =>
{
    var body = await JsonSerializer.DeserializeAsync<JsonElement>(req.Body, cancellationToken: ct);
    if (!body.TryGetProperty("challenge", out _) && !demo) // fail closed: no signing secret, no webhook
    {
        var signing = secrets.TryGet("monday-signing-secret");
        if (string.IsNullOrEmpty(signing) || !MondayOAuth.VerifyWebhook(req.Headers.Authorization.ToString(), signing))
            return Results.Unauthorized();
    }
    return Results.Ok(await api.MondayEventAsync(body, ct));
});

app.MapPost("/webhooks/slack", async (HttpRequest req, ScreeningApi api, CancellationToken ct) =>
{
    using var ms = new MemoryStream();
    await req.Body.CopyToAsync(ms, ct);
    var raw = ms.ToArray();
    if (!SlackSignature.Verify(secrets.TryGet("slack-signing-secret") ?? "", req.Headers["X-Slack-Request-Timestamp"].ToString(),
                               req.Headers["X-Slack-Signature"].ToString(), raw))
        return Results.Unauthorized();
    if (req.Headers.ContainsKey("X-Slack-Retry-Num")) return Results.Ok(new { ignored = "retry" });
    return Results.Ok(await api.SlackEventAsync(JsonSerializer.Deserialize<JsonElement>(raw), ct));
});

app.MapGet("/oauth/monday/start", (HttpContext http) =>
{
    if (http.RequestServices.GetService<MondayOAuth>() is not { } oauth) return Results.Problem("Monday OAuth is not configured", statusCode: 501);
    var url = oauth.AuthorizeUrl($"{options.PublicUrl}/oauth/monday/callback", out var state);
    http.Response.Cookies.Append("monday_oauth_state", state, new CookieOptions
    {
        HttpOnly = true,
        Secure = options.PublicUrl.StartsWith("https"),
        SameSite = SameSiteMode.Lax,
        MaxAge = TimeSpan.FromMinutes(10),
    });
    return Results.Redirect(url);
});

app.MapGet("/oauth/monday/callback", async (string? code, string? error, string? state, HttpContext http, CancellationToken ct) =>
{
    if (http.RequestServices.GetService<MondayOAuth>() is not { } oauth) return Results.Problem("Monday OAuth is not configured", statusCode: 501);
    var expected = http.Request.Cookies["monday_oauth_state"];
    if (string.IsNullOrEmpty(state) || string.IsNullOrEmpty(expected) || !Same(state, expected))
        return Results.BadRequest(new { error = "state does not match: start again at /oauth/monday/start" });
    http.Response.Cookies.Delete("monday_oauth_state");
    if (error is not null || string.IsNullOrEmpty(code)) return Results.BadRequest(new { error = error ?? "no code" });
    var token = await oauth.ExchangeCodeAsync(code, $"{options.PublicUrl}/oauth/monday/callback", ct);
    return Results.Ok(new { authorised = true, refreshable = !string.IsNullOrEmpty(token.RefreshToken) });
});

static bool Same(string a, string b) =>
    System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(a), System.Text.Encoding.UTF8.GetBytes(b));

bool JobAuthorised(HttpRequest req) =>
    secrets.TryGet("jobs-token") is { Length: > 0 } t && Same(req.Headers.Authorization.ToString(), $"Bearer {t}");

app.MapPost("/jobs/exco-poll", async (HttpRequest req, ScreeningApi api, CancellationToken ct) =>
    JobAuthorised(req) ? Results.Ok(await api.ExcoPollAsync(ct)) : Results.Unauthorized());

app.MapPost("/jobs/monitoring", async (HttpRequest req, ScreeningApi api, CancellationToken ct) =>
    JobAuthorised(req) ? Results.Ok(await api.MonitoringAsync(ct)) : Results.Unauthorized());

app.MapPost("/webhooks/searchworks", async (HttpRequest req, ScreeningApi api, CancellationToken ct) =>
    JobAuthorised(req)
        ? Results.Ok(await api.SearchWorksAlertAsync(await JsonSerializer.DeserializeAsync<JsonElement>(req.Body, cancellationToken: ct), ct))
        : Results.Unauthorized());

app.MapPost("/jobs/stale", async (HttpRequest req, ScreeningApi api, CancellationToken ct) =>
    JobAuthorised(req) ? Results.Ok(await api.StaleAsync(ct)) : Results.Unauthorized());

app.MapPost("/jobs/retry/{itemId}", async (string itemId, HttpRequest req, ScreeningRunner runner, CancellationToken ct) =>
    JobAuthorised(req) ? Results.Ok(await runner.RetryAsync(itemId, ct)) : Results.Unauthorized());

app.MapGet("/screenings/{itemId}", async (string itemId, HttpRequest req, ScreeningRunner runner, CancellationToken ct) =>
    !JobAuthorised(req) ? Results.Unauthorized()
        : await runner.StatusAsync(itemId, ct) is { } s ? Results.Ok(s) : Results.NotFound());

app.Run();

/// <summary>Runs webhook work in the background so Monday and Slack get their answer within seconds.</summary>
public sealed class BackgroundQueue(ILogger<BackgroundQueue> log) : BackgroundService, IWorkQueue
{
    private readonly Channel<Func<CancellationToken, Task>> _ch = Channel.CreateUnbounded<Func<CancellationToken, Task>>();
    public void Enqueue(Func<CancellationToken, Task> work) => _ch.Writer.TryWrite(work);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var work in _ch.Reader.ReadAllAsync(stoppingToken))
        {
            try { await work(stoppingToken); }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) // a timeout must not stop the queue
            {
                log.LogError(e, "screening work failed");
            }
        }
    }
}

public partial class Program
{
    /// <summary>System.Text.Json for every Cosmos document (records, JsonElement), not the SDK's Newtonsoft default.</summary>
    internal static CosmosClientOptions CosmosOptions() => new()
    {
        UseSystemTextJsonSerializerWithOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web) { PropertyNamingPolicy = null },
    };
}
