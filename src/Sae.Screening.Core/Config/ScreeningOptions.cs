namespace Sae.Screening.Core.Config;

/// <summary>
/// Every setting the system reads, bound from configuration (appsettings, environment variables, or the
/// container app settings). Secrets are never here: they come from Key Vault through <see cref="ISecrets"/>.
/// </summary>
public sealed class ScreeningOptions
{
    public const string Section = "Screening";

    public string AppEnv { get; set; } = "local";

    // Model provider (ADR-45): Claude through Microsoft Foundry, or Azure OpenAI as the fallback.
    public string LlmProvider { get; set; } = "foundry_claude"; // foundry_claude | azure_openai | none
    public string FoundryResource { get; set; } = "";
    public string FoundryModel { get; set; } = "claude-sonnet-5-5";
    public string AzureOpenAiEndpoint { get; set; } = "";
    public string AzureOpenAiDeployment { get; set; } = "";

    // Monday.com (ADR-44: OAuth app)
    public string MondayApiUrl { get; set; } = "https://api.monday.com/v2";
    public string MondayApiVersion { get; set; } = "2025-04";
    public string MondayBoardId { get; set; } = "";
    public string MondayStageColumnId { get; set; } = "stage";
    public string MondayClientId { get; set; } = "";
    public string MondayOAuthScopes { get; set; } = "boards:read boards:write updates:write users:read assets:read webhooks:write";
    public string PublicUrl { get; set; } = "http://localhost:8080";
    public string XcoEscalationUserId { get; set; } = ""; // Rethabile's Monday user id
    /// <summary>Monday user ids that may decide an EXCO flag on the item (the Slack-down route). Rethabile is always included.</summary>
    public string MondayExcoApproverIds { get; set; } = "";
    /// <summary>The screening forms copied into a new folder (session 2): SharePoint paths, empty = not copied. [confirm]</summary>
    public string ScreeningFormRooftopPath { get; set; } = "";
    public string ScreeningFormGroundMountPath { get; set; } = "";
    /// <summary>A screening that has waited this long, or whose due date is this close, is raised on the item (session 2).</summary>
    public int StaleAfterDays { get; set; } = 7;
    public int DueSoonDays { get; set; } = 3;

    // Microsoft Graph and SharePoint (Sites.Selected)
    public string GraphTenantId { get; set; } = "";
    public string GraphClientId { get; set; } = "";
    public string SharePointSiteId { get; set; } = "";
    public string SharePointScreeningsPath { get; set; } = "Environmental Screenings";
    public string SharePointResearchPaths { get; set; } = "Environmental Screenings";
    public string AnnexureAPath { get; set; } = "";
    public string SharePointLayersPath { get; set; } = "";
    public string LayersLocalPath { get; set; } = ""; // Azure Files mount with the screening layers

    // Slack, the EXCO channel (ADR-33, ADR-35, ADR-54)
    public string SlackExcoChannelId { get; set; } = "";
    public string ExcoApproverSlackIds { get; set; } = "";

    // Research (ADR-47, ADR-56) and SearchWorks (ADR-58)
    public bool WebResearchEnabled { get; set; } = true;
    public string ResearchBackend { get; set; } = "tavily"; // tavily | off
    public string SearchWorksApiUrl { get; set; } = "";
    public string SearchWorksClientId { get; set; } = "";

    // Checkpoints of the screening workflow (a screening can wait days for a person)
    public string CheckpointStore { get; set; } = "file"; // file | cosmos
    public string CheckpointPath { get; set; } = "./checkpoints";
    public string CosmosEndpoint { get; set; } = "";
    public string CosmosDatabase { get; set; } = "screening";
    public string CosmosContainer { get; set; } = "checkpoints";

    public string KeyVaultUrl { get; set; } = "";

    public IReadOnlyList<string> MondayExcoApprovers =>
        new[] { XcoEscalationUserId }.Concat(MondayExcoApproverIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(x => x.Length > 0).Distinct().ToList();

    public IReadOnlySet<string> ExcoApprovers =>
        ExcoApproverSlackIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();

    public IReadOnlyList<string> ResearchRoots =>
        SharePointResearchPaths.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Trim('/')).ToList();
}

/// <summary>Secrets by Key Vault name (monday-client-secret, slack-bot-token, ...).</summary>
public interface ISecrets
{
    string Get(string name);
    string? TryGet(string name);
}

/// <summary>Environment variables: monday-client-secret is read from MONDAY_CLIENT_SECRET. Local runs and tests.</summary>
public sealed class EnvironmentSecrets : ISecrets
{
    public string? TryGet(string name) => Environment.GetEnvironmentVariable(name.ToUpperInvariant().Replace('-', '_'));
    public string Get(string name) => TryGet(name) ?? throw new InvalidOperationException($"secret {name} is not set");
}
