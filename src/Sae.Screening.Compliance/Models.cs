namespace Sae.Screening.Compliance;

public sealed record Entity(string Role, string Name, string? Registration = null, string Activity = "",
                            bool PrivateIndividual = false); // role: client | parent

public sealed class Project
{
    public string SiteName { get; set; } = "";
    public string SiteId { get; set; } = "";
    public string Description { get; set; } = "";
    public string ProjectType { get; set; } = "";
    public string Location { get; set; } = "";
    public string ScreeningType { get; set; } = "";
    public string ContractType { get; set; } = "";
    public string Funder { get; set; } = "";
    public string ResearchedActivities { get; set; } = ""; // what online research found the company does

    /// <summary>The project as text. Researched activities are for the model only: online research never raises a
    /// flag by keyword (ADR-47).</summary>
    public string AsText(bool includeResearch = true)
    {
        var parts = new (string Key, string Value)[]
        {
            ("site name", SiteName), ("site id", SiteId), ("description", Description), ("project type", ProjectType),
            ("location", Location), ("screening type", ScreeningType), ("contract type", ContractType),
            ("funder", Funder), ("researched activities", includeResearch ? ResearchedActivities : ""),
        };
        return string.Join("\n", parts.Where(p => !string.IsNullOrWhiteSpace(p.Value)).Select(p => $"{p.Key}: {p.Value}"));
    }
}

/// <summary>One piece of KYC evidence: from the SearchWorks report (source = file and page) or online (source = URL).</summary>
public sealed record KycHit(string EntityName, string Category, string Source, string? Registration = null,
                            string Summary = "", string SourceDate = "");

public sealed record Finding(string Kind, string Severity, string Entity, string Detail, string Source,
                             string Category = "", string SourceDate = "", string CriterionId = "");
// kind: exclusion | kyc ; severity: flag | note

public sealed record AnnexureInfo(string Name, string Version, bool IsFallback, int Criteria);
public sealed record KycInfo(bool Ran, string SkippedReason);

/// <summary>The full result. KYC details live here and in the check document only (ADR-41).</summary>
public sealed record ComplianceRun(
    string Status, string Reasons, string Issue, IReadOnlyList<Finding> Findings, AnnexureInfo Annexure,
    IReadOnlyDictionary<string, string> ListVersions, KycInfo Kyc, string ContractType, string RulesVersion,
    string CheckedAt);

public interface IKycProvider
{
    Task<IReadOnlyList<KycHit>> CheckAsync(Entity entity, CancellationToken ct = default);
}

public sealed class NoKycHits : IKycProvider
{
    public Task<IReadOnlyList<KycHit>> CheckAsync(Entity entity, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<KycHit>>([]);
}

public sealed class StaticKycHits(params KycHit[] hits) : IKycProvider
{
    public Task<IReadOnlyList<KycHit>> CheckAsync(Entity entity, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<KycHit>>(hits.Where(h => h.EntityName == entity.Name).ToList());
}
