using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using Sae.Screening.Core.Domain;

namespace Sae.Screening.Spatial;

public sealed class SiteGeometryException(string message) : ArgumentException(message);

/// <summary>
/// The Spatial Analysis agent (session 3): the standard model, layer by layer, the way the team does it in QGIS.
/// National layers plus the site's province files; overlap and proximity (the agent draws the buffer at the
/// catalogue distance); the attribute that matters per hit; the risk from the attribute rules. A spatial finding
/// never stops the screening: a high-risk item is the focus of an on-site investigation (ADR-48, ADR-50).
/// </summary>
public sealed class SpatialService(ILayerSource? layers)
{
    public static readonly string[] RiskOrder = ["negligible", "low", "medium", "high"];

    public async Task<SpatialResult> RunAsync(string siteWkt, string screeningType, CancellationToken ct = default)
    {
        var catalogue = LayerCatalogue.Load();
        var site = new WKTReader().Read(siteWkt);
        var (metric, epsg) = Projection.ToMetric(site);
        var margin = catalogue.Layers.Select(e => e.BufferM ?? 0).DefaultIfEmpty(0).Max() + 1000;
        var extent = metric.EnvelopeInternal.Copy();
        extent.ExpandBy(margin);
        var loaded = layers is null ? null : await layers.LoadAsync(catalogue, extent, epsg, ct);
        if (loaded is null)
        {
            var configured = catalogue.Layers.Count(e => e.BufferM is not null);
            return new SpatialResult("stub", catalogue.Version, [],
                $"Waiting for the confirmed layer catalogue and the layers ({configured}/{catalogue.Layers.Count} layers have a buffer).");
        }
        return Run(metric, screeningType, catalogue, loaded);
    }

    public SpatialResult Run(Geometry metricSite, string screeningType, LayerCatalogue catalogue,
                             IReadOnlyDictionary<string, IReadOnlyList<LayerFeature>> layers)
    {
        var rooftopPoint = screeningType == "rooftop" && metricSite is Point or MultiPoint; // session 2: a point is fine for a rooftop
        if (metricSite is not (Polygon or MultiPolygon) && !rooftopPoint)
            throw new SiteGeometryException($"site is a {metricSite.GeometryType}; a polygon is required");

        var province = SiteProvince(metricSite, catalogue, layers);
        var findings = new List<SpatialFinding>();
        foreach (var e in catalogue.Layers)
        {
            if (e.Id == catalogue.ProvinceLayer) continue; // picks the province files, not a screening layer
            var b = new SpatialFinding
            {
                Layer = e.Name,
                Source = e.Source,
                SourceDate = e.SourceDate,
                BufferM = e.BufferM,
                Meaning = e.Meaning,
                Legislation = e.Legislation,
                ChecklistItem = e.ChecklistItem,
            };
            if (e.Scope == "province" && province is not null && e.Province is not null
                && !string.Equals(e.Province, province, StringComparison.OrdinalIgnoreCase))
            {
                findings.Add(b with { Result = "not_applicable", Reason = $"other province (site in {province})" });
                continue;
            }
            if (screeningType == "rooftop" && e.Rooftop == "not_applicable")
            {
                findings.Add(b with { Result = "not_applicable", Reason = "rooftop, by catalogue rule" });
                continue;
            }
            if (e.BufferM is null || e.HitRule is null)
            {
                findings.Add(b with { Result = "not_configured", NeedsHuman = true, Reason = "catalogue entry incomplete: buffer or rule not set" });
                continue;
            }
            if (!layers.TryGetValue(e.Id, out var feats))
            {
                findings.Add(b with { Result = "layer_missing", NeedsHuman = true, Reason = "layer file not found" });
                continue;
            }

            var buffered = metricSite.Buffer(e.BufferM.Value);
            var siteHits = feats.Where(f => f.Geometry.Intersects(metricSite)).ToList();
            var bufferHits = feats.Where(f => f.Geometry.Intersects(buffered)).ToList();
            var hits = siteHits.Count > 0 ? siteHits : bufferHits;
            if (hits.Count == 0)
            {
                findings.Add(b with { Result = "no_hit" });
                continue;
            }
            var risk = Risk(e, hits);
            var high = risk == "high";
            findings.Add(b with
            {
                Result = siteHits.Count > 0 ? "site_hit" : "buffer_hit",
                DistanceM = Math.Round(hits.Min(h => h.Geometry.Distance(metricSite)), 1),
                Attributes = hits.Select(h => e.Attribute is { } a
                    ? new Dictionary<string, string?> { [a] = h.Attributes.TryGetValue(a, out var v) ? v : null }
                    : h.Attributes.ToDictionary(kv => kv.Key, kv => kv.Value)).ToList(),
                NeedsHuman = e.HitRule == "flag" || high,
                Reason = $"rule: {e.HitRule}" + (risk is null ? "" : $", risk {risk} by attribute"),
                Risk = risk,
                Triggers = [.. e.Triggers],
                OnSiteCheck = high,
            });
        }
        return new SpatialResult("done", catalogue.Version, findings, "Spatial model over the screening layers");
    }

    /// <summary>The province the site is in, from the province boundaries layer (largest overlap wins).</summary>
    public static string? SiteProvince(Geometry site, LayerCatalogue catalogue,
                                       IReadOnlyDictionary<string, IReadOnlyList<LayerFeature>> layers)
    {
        if (catalogue.ProvinceLayer is null || !layers.TryGetValue(catalogue.ProvinceLayer, out var feats) || feats.Count == 0)
            return null;
        var best = feats.MaxBy(f => f.Geometry.Intersection(site).Area);
        if (best.Geometry is null || best.Geometry.Intersection(site).Area == 0) return null;
        foreach (var key in new[] { "province", "PROVINCE", "name", "NAME" })
            if (best.Attributes.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v)) return v;
        return null;
    }

    private static string? Risk(LayerEntry e, IEnumerable<LayerFeature> hits)
    {
        if (e.AttributeRules is not { Count: > 0 } rules || e.Attribute is null) return null;
        var levels = hits.Select(h => h.Attributes.TryGetValue(e.Attribute, out var v) && v is not null && rules.TryGetValue(v, out var lv) ? lv : null)
            .Where(lv => lv is not null && RiskOrder.Contains(lv)).ToList();
        return levels.Count == 0 ? null : levels.MaxBy(lv => Array.IndexOf(RiskOrder, lv));
    }
}
