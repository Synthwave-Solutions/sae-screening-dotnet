namespace Sae.Screening.Core.Domain;

/// <summary>
/// The one object that travels through the Coordinator workflow, stored in the workflow's shared state and
/// checkpointed with it. KYC details never enter it (ADR-41): compliance is a verdict and a document link.
/// </summary>
public sealed class ScreeningState
{
    public string ScreeningId { get; set; } = ""; // the Monday item id, also the workflow session id
    public string BoardId { get; set; } = "";
    public Dictionary<string, string> Fields { get; set; } = new();

    // intake
    public List<string> Missing { get; set; } = [];
    public string? SiteWkt { get; set; } // WGS84 polygon from the request file, as WKT
    public double? SiteAreaHa { get; set; }
    public string? SiteCrs { get; set; } // metric CRS (UTM zone) for buffers and areas
    public string? EnvRep { get; set; }

    // workspace
    public string FolderPath { get; set; } = ""; // for Graph calls
    public string FolderUrl { get; set; } = ""; // for people

    // plan and approval (gate 1)
    public string? PlanDocUrl { get; set; }
    public int PlanRevision { get; set; }
    public bool PlanApproved { get; set; }
    public string PlanFeedback { get; set; } = "";

    // compliance (gate 2)
    public ComplianceSummary? Compliance { get; set; }
    public ExcoDecision? Exco { get; set; }

    // specialists and report
    public SpatialResult? Spatial { get; set; }
    public DffeResult? Dffe { get; set; }
    public FactCheckResult? FactCheck { get; set; }
    public string? ReportUrl { get; set; }
    public string? ReportSummary { get; set; }
    public string? Outcome { get; set; } // go | conditional | not_compliant: a proposal, the rep decides
    public List<string> OutcomeReasons { get; set; } = [];

    public List<string> Events { get; set; } = [];

    public string Field(string key) => Fields.TryGetValue(key, out var v) ? v ?? "" : "";
    public ScreeningState Log(string e) { Events.Add($"{DateTimeOffset.UtcNow:yyyy-MM-ddTHH:mm:ssZ} {e}"); return this; }
}

public sealed record ComplianceSummary(
    string Status, string Issue, int Flags, int Notes, IReadOnlyList<string> FlagKinds,
    IReadOnlyDictionary<string, string> ListVersions, string RulesVersion, string ContractType, bool KycRan,
    string CheckedAt, string DocUrl, SlackThread? Slack = null);

public sealed record SlackThread(string Channel, string Ts, string Permalink);

public sealed record ExcoDecision(string Decision, string By, string At, string Grounds, string Channel, string Permalink = "");

public sealed record SpatialFinding
{
    public string Layer { get; init; } = "";
    public string? Source { get; init; }
    public string? SourceDate { get; init; }
    public double? BufferM { get; init; }
    public string Result { get; init; } = ""; // site_hit | buffer_hit | no_hit | not_applicable | not_configured | layer_missing
    public double? DistanceM { get; init; }
    public List<Dictionary<string, string?>> Attributes { get; init; } = [];
    public string? Meaning { get; init; }
    public string? Legislation { get; init; }
    public bool NeedsHuman { get; init; }
    public string Reason { get; init; } = "";
    public string? Risk { get; init; } // high | medium | low | negligible
    public string? ChecklistItem { get; init; }
    public List<string> Triggers { get; init; } = [];
    public bool OnSiteCheck { get; init; }
}

public sealed record SpatialResult(string Status, string CatalogueVersion, IReadOnlyList<SpatialFinding> Findings,
                                   string Note = "", string? DocUrl = null);

public sealed record DffeResult(string Status, IReadOnlyDictionary<string, string> Ratings,
                                IReadOnlyList<string> SpecialistAssessments, IReadOnlyList<DffeDifference> Differences,
                                string Source = "", IReadOnlyList<string>? Emfs = null,
                                IReadOnlyDictionary<string, IReadOnlyList<string>>? Features = null);

public sealed record DffeDifference(string Theme, string DffeRating, IReadOnlyList<string> GisLayers);

public sealed record FactCheckResult(string Status, IReadOnlyList<string> Unsupported);
