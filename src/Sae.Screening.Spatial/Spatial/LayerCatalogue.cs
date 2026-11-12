using Sae.Screening.Core;

namespace Sae.Screening.Spatial;

/// <summary>
/// The layer catalogue (resources/spatial/layer_catalogue.yaml): the Spatial agent's system instruction.
/// The agent applies it: it draws the buffers itself, but never chooses a distance or a rule (ADR-10, SP-D01).
/// </summary>
public sealed class LayerCatalogue
{
    public string Version { get; set; } = "";
    public string Owner { get; set; } = "";
    public string? ProvinceLayer { get; set; }
    public List<LayerEntry> Layers { get; set; } = [];

    public static LayerCatalogue Load() => Resources.Yaml<LayerCatalogue>("spatial", "layer_catalogue.yaml");

    public LayerCatalogue Clone() => new()
    {
        Version = Version,
        Owner = Owner,
        ProvinceLayer = ProvinceLayer,
        Layers = Layers.Select(l => l with { AttributeRules = l.AttributeRules is null ? null : new(l.AttributeRules), Triggers = [.. l.Triggers] }).ToList(),
    };
}

public sealed record LayerEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Theme { get; set; }
    public string? Question { get; set; }
    public string? File { get; set; }
    public string Scope { get; set; } = "national"; // national | province
    public string? Province { get; set; }
    public string? Source { get; set; }
    public string? SourceDate { get; set; }
    public string? Attribute { get; set; }
    public Dictionary<string, string>? AttributeRules { get; set; } // value -> high | medium | low | negligible
    public double? BufferM { get; set; }
    public string? HitRule { get; set; } // note | flag
    public string? Meaning { get; set; }
    public string? Legislation { get; set; }
    public string? ChecklistItem { get; set; }
    public List<string> Triggers { get; set; } = [];
    public string? Rooftop { get; set; } // applies | not_applicable
}
