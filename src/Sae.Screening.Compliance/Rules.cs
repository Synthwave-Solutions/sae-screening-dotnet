using Sae.Screening.Core;
using YamlDotNet.Serialization;

namespace Sae.Screening.Compliance;

/// <summary>resources/compliance/rules.yaml, as decided in working session 3. The agent applies it, it does not improvise.</summary>
public sealed class ComplianceRules
{
    [YamlMember(Alias = "version")] public string Version { get; set; } = "";
    [YamlMember(Alias = "apply_to")] public List<string> ApplyTo { get; set; } = [];
    [YamlMember(Alias = "annexure_a")] public AnnexureRules AnnexureA { get; set; } = new();
    [YamlMember(Alias = "kyc")] public KycRules Kyc { get; set; } = new();
    [YamlMember(Alias = "contract_type")] public ContractTypes ContractType { get; set; } = new();
    [YamlMember(Alias = "hard_stop_on")] public List<string> HardStopOn { get; set; } = [];
    [YamlMember(Alias = "monitoring")] public MonitoringConfig Monitoring { get; set; } = new();

    public static ComplianceRules Load() => Resources.Yaml<ComplianceRules>("compliance", "rules.yaml");
}

public sealed class AnnexureRules
{
    [YamlMember(Alias = "supplementary")] public List<string> Supplementary { get; set; } = [];
    [YamlMember(Alias = "fallback")] public FallbackList Fallback { get; set; } = new();
}

public sealed class FallbackList
{
    [YamlMember(Alias = "name")] public string Name { get; set; } = "";
    [YamlMember(Alias = "version")] public string Version { get; set; } = "";
    [YamlMember(Alias = "criteria")] public List<CriterionYaml> Criteria { get; set; } = [];
}

public sealed class CriterionYaml
{
    [YamlMember(Alias = "id")] public string? Id { get; set; }
    [YamlMember(Alias = "text")] public string Text { get; set; } = "";
    [YamlMember(Alias = "keywords")] public List<string> Keywords { get; set; } = [];
}

public sealed class KycRules
{
    [YamlMember(Alias = "categories")] public List<string> Categories { get; set; } = [];
    [YamlMember(Alias = "always_flag")] public List<string> AlwaysFlag { get; set; } = [];
    [YamlMember(Alias = "require_identifier_match")] public bool RequireIdentifierMatch { get; set; } = true;
    [YamlMember(Alias = "skip_when")] public List<string> SkipWhen { get; set; } = [];
    [YamlMember(Alias = "online_research")] public OnlineResearchRules OnlineResearch { get; set; } = new();
}

public sealed class OnlineResearchRules
{
    [YamlMember(Alias = "enabled")] public bool Enabled { get; set; } = true;
    [YamlMember(Alias = "can_flag")] public bool CanFlag { get; set; }
    [YamlMember(Alias = "clarify_exclusions")] public bool ClarifyExclusions { get; set; } = true;
    [YamlMember(Alias = "max_searches")] public int MaxSearches { get; set; } = 8;
    [YamlMember(Alias = "trusted_sources")] public List<string> TrustedSources { get; set; } = [];
    [YamlMember(Alias = "ignore_sources")] public List<string> IgnoreSources { get; set; } = [];
}

/// <summary>ADR-37: the contract type changes how legal and reliability concerns weigh.</summary>
public sealed class ContractTypes
{
    [YamlMember(Alias = "field")] public string Field { get; set; } = "contract_type";
    [YamlMember(Alias = "ppa")] public ContractTypeRule Ppa { get; set; } = new();
    [YamlMember(Alias = "outright_purchase")] public ContractTypeRule OutrightPurchase { get; set; } = new();
    [YamlMember(Alias = "unknown")] public ContractTypeRule Unknown { get; set; } = new();

    public ContractTypeRule Rule(string key) => key switch { "ppa" => Ppa, "outright_purchase" => OutrightPurchase, _ => Unknown };
}

public sealed class ContractTypeRule
{
    [YamlMember(Alias = "labels")] public List<string> Labels { get; set; } = [];
    [YamlMember(Alias = "flag_categories")] public List<string> FlagCategories { get; set; } = [];
}

public sealed class MonitoringConfig
{
    [YamlMember(Alias = "field")] public string Field { get; set; } = "monitor_client";
    [YamlMember(Alias = "proposal_field")] public string ProposalField { get; set; } = "proposal_status";
    [YamlMember(Alias = "stop_on")] public List<string> StopOn { get; set; } = ["lost"];
    [YamlMember(Alias = "interval_days")] public int IntervalDays { get; set; } = 7;
}

/// <summary>ADR-39: monitoring is opt-in per item and stops when the proposal is lost.</summary>
public static class MonitoringRules
{
    public static bool Wanted(IReadOnlyDictionary<string, string> fields) => Wanted(fields, ComplianceRules.Load());

    public static bool Wanted(IReadOnlyDictionary<string, string> fields, ComplianceRules rules)
    {
        var cfg = rules.Monitoring;
        var proposal = (fields.GetValueOrDefault(cfg.ProposalField) ?? "").Trim().ToLowerInvariant();
        if (cfg.StopOn.Contains(proposal)) return false;
        return ComplianceAgent.Yes(fields.GetValueOrDefault(cfg.Field));
    }
}
