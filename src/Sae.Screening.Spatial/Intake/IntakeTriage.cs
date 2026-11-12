using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using Sae.Screening.Core;
using Sae.Screening.Core.Ports;

namespace Sae.Screening.Spatial;

public sealed record IntakeResult(IReadOnlyList<string> Missing, string? SiteWkt, double? AreaHa, string? Crs, string? Problem);

public sealed class IntakeRequirements
{
    public string Version { get; set; } = "";
    public List<string> Common { get; set; } = [];
    public List<string> Rooftop { get; set; } = [];
    public List<string> GroundMount { get; set; } = [];
    public List<string> Recommended { get; set; } = [];
    public List<string> AskSales { get; set; } = [];
    public GeometryRules Geometry { get; set; } = new();

    public sealed class GeometryRules
    {
        public bool RequirePolygon { get; set; } = true;
        public bool RooftopAcceptsPoint { get; set; } = true;
        public double MaxAreaHa { get; set; } = 5000;
        public double MinAreaM2 { get; set; } = 50;
    }

    public static IntakeRequirements Load() => Resources.Yaml<IntakeRequirements>("intake", "requirements.yaml");
}

/// <summary>
/// Intake & Triage: is the request complete and correct for its type, and is the site a usable polygon?
/// Deterministic. Wrong input goes back to the sales or engineering rep, never a hard stop.
/// </summary>
public static class IntakeTriage
{
    public static IntakeResult Check(IReadOnlyDictionary<string, string> fields, NamedFile? siteFile) =>
        Check(fields, siteFile, IntakeRequirements.Load());

    public static IntakeResult Check(IReadOnlyDictionary<string, string> fields, NamedFile? siteFile, IntakeRequirements req)
    {
        string F(string k) => fields.TryGetValue(k, out var v) ? v ?? "" : "";
        var type = F("screening_type");
        var needed = req.Common.Concat(type switch { "rooftop" => req.Rooftop, "ground_mount" => req.GroundMount, _ => [] });
        var missing = needed.Where(f => string.IsNullOrWhiteSpace(F(f))).ToList();
        if (type.Length > 0 && type is not ("rooftop" or "ground_mount")) missing.Add("screening_type (rooftop or ground_mount)");

        if (siteFile is null)
        {
            if (!missing.Contains("spatial_data")) missing.Add("spatial_data (the file could not be read)");
            return new IntakeResult(missing, null, null, null, "no spatial file on the request");
        }

        Geometry geom;
        try { geom = SiteFile.Parse(siteFile.Content, siteFile.Name); }
        catch (Exception ex) when (ex is not OperationCanceledException) // any unreadable file is missing information
        {
            var problem = $"spatial_data (the file could not be read: {ex.Message.Split('\n')[0]})";
            missing.Add(problem);
            return new IntakeResult(missing, null, null, null, problem);
        }

        if (type == "rooftop" && req.Geometry.RooftopAcceptsPoint && geom is Point or MultiPoint)
        {
            var (_, pointEpsg) = Projection.ToMetric(geom); // session 2: a point is fine for a rooftop
            return new IntakeResult(missing, new WKTWriter().Write(geom), null, pointEpsg, null);
        }

        if (geom is (Polygon or MultiPolygon) && !geom.IsValid)
        {
            var reason = new NetTopologySuite.Operation.Valid.IsValidOp(geom).ValidationError?.Message ?? "invalid geometry";
            var problem = $"spatial_data (the site polygon is not valid: {reason})";
            missing.Add(problem);
            return new IntakeResult(missing, null, null, null, problem);
        }

        if (geom is not (Polygon or MultiPolygon))
        {
            const string problem = "spatial_data (a polygon of the site, not a point)";
            if (req.Geometry.RequirePolygon) missing.Add(problem);
            return new IntakeResult(missing, null, null, null, problem);
        }

        var (metric, epsg) = Projection.ToMetric(geom);
        var areaHa = metric.Area / 10_000;
        string? issue = null;
        if (areaHa > req.Geometry.MaxAreaHa || metric.Area < req.Geometry.MinAreaM2)
        {
            issue = $"spatial_data (site area {areaHa:F1} ha looks wrong, please check the file)";
            missing.Add(issue);
        }
        return new IntakeResult(missing, new WKTWriter().Write(geom), Math.Round(areaHa, 2), epsg, issue);
    }
}
