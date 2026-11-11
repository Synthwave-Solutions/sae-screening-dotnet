using NetTopologySuite.Geometries;
using NetTopologySuite.IO.Esri;

namespace Sae.Screening.Spatial;

/// <summary>Where the screening layers come from. Geometries are returned in the site's UTM zone.</summary>
public interface ILayerSource
{
    Task<IReadOnlyDictionary<string, IReadOnlyList<LayerFeature>>?> LoadAsync(
        LayerCatalogue catalogue, Envelope metricExtent, string utmEpsg, CancellationToken ct = default);
}

/// <summary>Geometries already in metres, keyed by catalogue layer id. Tests and demos.</summary>
public sealed class InMemoryLayerSource(IReadOnlyDictionary<string, IReadOnlyList<LayerFeature>>? layers) : ILayerSource
{
    public Task<IReadOnlyDictionary<string, IReadOnlyList<LayerFeature>>?> LoadAsync(
        LayerCatalogue catalogue, Envelope metricExtent, string utmEpsg, CancellationToken ct = default) => Task.FromResult(layers);
}

/// <summary>
/// The screening layers as shapefiles under a root folder (the Azure Files mount, LayersLocalPath). Each catalogue
/// entry with a file is read, reprojected from its .prj to the site's UTM zone, and filtered to the extent around
/// the site (largest buffer plus a margin), so a 7 GB layer set stays fast. The province boundaries layer is read
/// the same way when the catalogue lists it.
/// </summary>
public sealed class ShapefileLayerSource(string rootPath) : ILayerSource
{
    public Task<IReadOnlyDictionary<string, IReadOnlyList<LayerFeature>>?> LoadAsync(
        LayerCatalogue catalogue, Envelope metricExtent, string utmEpsg, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
            return Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<LayerFeature>>?>(null);

        var target = Projection.UtmFromEpsg(utmEpsg);
        var extent = new GeometryFactory().ToGeometry(metricExtent);
        var outp = new Dictionary<string, IReadOnlyList<LayerFeature>>();
        foreach (var entry in catalogue.Layers.Where(e => !string.IsNullOrWhiteSpace(e.File)))
        {
            ct.ThrowIfCancellationRequested();
            var path = Path.Combine(rootPath, entry.File!);
            if (!File.Exists(path)) continue; // reported as layer_missing by the model
            var prj = Path.ChangeExtension(path, ".prj");
            var source = Projection.FromPrj(File.Exists(prj) ? File.ReadAllText(prj) : null);
            var feats = new List<LayerFeature>();
            foreach (var f in Shapefile.ReadAllFeatures(path))
            {
                if (f.Geometry is null || f.Geometry.IsEmpty) continue;
                var g = Projection.Transform(f.Geometry, source, target);
                if (!g.EnvelopeInternal.Intersects(metricExtent) || !g.Intersects(extent)) continue;
                var attrs = f.Attributes.GetNames().ToDictionary(n => n, n => f.Attributes[n]?.ToString());
                feats.Add((g, attrs));
            }
            outp[entry.Id] = feats;
        }
        return Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<LayerFeature>>?>(outp);
    }
}
