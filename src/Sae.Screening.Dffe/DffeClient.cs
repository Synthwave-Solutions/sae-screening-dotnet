using System.Text.Json;

namespace Sae.Screening.Dffe;

public sealed class DffeException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Client for the backend of the DFFE National Web-based Environmental Screening Tool.
/// The tool runs on a public ArcGIS Enterprise server: the sensitivity layers, the original data, the EMF outlines and
/// the methodology configuration can be read without a login. This client only reads; it never creates a report
/// on the DFFE side.
/// </summary>
public sealed class DffeClient(HttpClient http, DffeOptions? options = null)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly SemaphoreSlim _gate = new((options ?? new DffeOptions()).MaxParallel);
    private (DateTimeOffset At, List<Methodology> List)? _cache;

    public DffeOptions Options { get; } = options ?? new DffeOptions();

    // ---- configuration ----------------------------------------------------------------------------------------

    /// <summary>All methodologies (Solar PV, Wind, General and about 80 activity types), cached for an hour.</summary>
    public async Task<IReadOnlyList<Methodology>> GetMethodologiesAsync(CancellationToken ct = default)
    {
        if (_cache is { } c && DateTimeOffset.UtcNow - c.At < TimeSpan.FromHours(1)) return c.List;
        using var doc = await GetJsonAsync(Options.ConfigUrl, ct);
        var list = doc.RootElement.Deserialize<MethodologyList>(Json)?.MethodologyObjects ?? [];
        if (list.Count == 0) throw new DffeException("The DFFE configuration service returned no methodologies.");
        _cache = (DateTimeOffset.UtcNow, list);
        return list;
    }

    public async Task<Methodology> GetMethodologyAsync(string name, CancellationToken ct = default) =>
        (await GetMethodologiesAsync(ct)).FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? throw new DffeException($"Methodology '{name}' not found in the DFFE configuration.");

    /// <summary>The data version of a methodology. A higher number than last time means DFFE updated its layers.</summary>
    public async Task<int> GetDataVersionAsync(string methodology = "Solar PV", CancellationToken ct = default) =>
        (await GetMethodologyAsync(methodology, ct)).Version;

    // ---- screening --------------------------------------------------------------------------------------------

    /// <summary>
    /// Screen a site: per theme the highest sensitivity of the Combined Sensitivity layer that touches the polygon,
    /// with the features behind it, plus the EMFs and development zones the site falls in. A theme that fails is
    /// reported in <see cref="DffeScreening.Errors"/> and the rest still comes back.
    /// </summary>
    public async Task<DffeScreening> ScreenAsync(GeoPolygon site, string methodology = "Solar PV", CancellationToken ct = default)
    {
        var m = await GetMethodologyAsync(methodology, ct);
        var errors = new List<string>();
        var themeTasks = m.CombinedLayers.Select(async layer =>
        {
            var url = $"{m.RelativeMapServiceUrl}/{layer.AgsLayerId}";
            try
            {
                var rows = await QueryAsync(url, site, "SENSITIVIT,SENSFEAT", ct);
                var rated = rows.Select(r => (Level: SensitivityText.Parse(Str(r, "SENSITIVIT")), Feature: Str(r, "SENSFEAT"))).ToList();
                var top = rated.Count == 0 ? Sensitivity.None : rated.Max(r => r.Level);
                var feats = rated.Where(r => r.Level == top && r.Feature.Length > 0).Select(r => r.Feature)
                                 .Distinct().Order().ToList();
                return new ThemeSensitivity(layer.ThemeName, top, feats, url);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                lock (errors) errors.Add($"{layer.ThemeName}: {e.Message}");
                return null;
            }
        }).ToList();
        var emfTask = SafeAsync(() => GetEmfsAsync(site, ct), errors, "EMF");
        var zoneTask = SafeAsync(async () => (IReadOnlyList<string>)(await QueryAsync(Options.DevelopmentZoneLayerUrl, site, "Descriptio,Category", ct))
            .Select(r => Str(r, "Category") is { Length: > 0 } c ? $"{Str(r, "Descriptio")} ({c})" : Str(r, "Descriptio"))
            .Where(s => s.Length > 0).Distinct().Order().ToList(), errors, "Development zones");

        var themes = (await Task.WhenAll(themeTasks)).Where(t => t is not null).Cast<ThemeSensitivity>()
                                                      .OrderBy(t => t.Theme).ToList();
        return new DffeScreening(m.Name, m.Version, DateTimeOffset.UtcNow, themes,
            await emfTask ?? [], await zoneTask ?? [], errors.Order().ToList());
    }

    /// <summary>The EMFs whose outline touches the site (or all 15 when no site is given).</summary>
    public async Task<IReadOnlyList<EmfHit>> GetEmfsAsync(GeoPolygon? site = null, CancellationToken ct = default)
    {
        var rows = site is null
            ? await QueryWhereAsync(Options.EmfLayerUrl, "1=1", "Name,Document", ct)
            : await QueryAsync(Options.EmfLayerUrl, site, "Name,Document", ct);
        return rows.Select(r => new EmfHit(Str(r, "Name"), Str(r, "Document"))).OrderBy(e => e.Name).ToList();
    }

    /// <summary>Attributes of every feature in a layer that intersects the site (no geometry).</summary>
    public async Task<IReadOnlyList<JsonElement>> QueryAsync(string layerUrl, GeoPolygon site, string outFields = "*",
                                                             CancellationToken ct = default)
    {
        var form = new Dictionary<string, string>
        {
            ["geometry"] = site.ToEsriJson(), ["geometryType"] = "esriGeometryPolygon", ["inSR"] = "4326",
            ["spatialRel"] = "esriSpatialRelIntersects", ["outFields"] = outFields,
            ["returnGeometry"] = "false", ["f"] = "json",
        };
        return await QueryPagedAsync(layerUrl, form, ct);
    }

    public Task<IReadOnlyList<JsonElement>> QueryWhereAsync(string layerUrl, string where, string outFields = "*",
                                                            CancellationToken ct = default) =>
        QueryPagedAsync(layerUrl, new Dictionary<string, string>
        {
            ["where"] = where, ["outFields"] = outFields, ["returnGeometry"] = "false", ["f"] = "json",
        }, ct);

    private async Task<IReadOnlyList<JsonElement>> QueryPagedAsync(string layerUrl, Dictionary<string, string> form, CancellationToken ct)
    {
        var all = new List<JsonElement>();
        for (var offset = 0; ; offset += Options.PageSize)
        {
            form["resultOffset"] = offset.ToString();
            form["resultRecordCount"] = Options.PageSize.ToString();
            using var doc = await PostFormAsync($"{layerUrl}/query", form, ct);
            var feats = doc.RootElement.GetProperty("features");
            foreach (var f in feats.EnumerateArray()) all.Add(f.GetProperty("attributes").Clone());
            var more = doc.RootElement.TryGetProperty("exceededTransferLimit", out var ex) && ex.GetBoolean();
            if (!more) return all;
        }
    }

    // ---- layer data -------------------------------------------------------------------------------------------

    /// <summary>
    /// Clip the layers of a methodology to the site on the DFFE server and return the zip (shapefiles), the same
    /// download the website offers. Runs as an asynchronous geoprocessing job, typically under a minute per theme.
    /// </summary>
    public async Task<byte[]> ExtractLayersAsync(GeoPolygon site, string theme, string methodology = "Solar PV",
                                                 string fileName = "dffe_extract", CancellationToken ct = default)
    {
        var form = new Dictionary<string, string>
        {
            ["Configuration_Service_Url"] = Options.ConfigUrl,
            ["Methodology"] = methodology,
            ["Theme"] = theme,
            ["Area_of_Interest"] = site.ToEsriFeatureSet(),
            ["Feature_Format"] = "Shapefile - SHP - .shp",
            ["Raster_Format"] = "ESRI GRID - GRID",
            ["Spatial_Reference"] = "Same as Input",
            ["Output_File_Name"] = fileName,
            ["f"] = "json",
        };
        string jobId;
        using (var submit = await PostFormAsync($"{Options.ExtractTaskUrl}/submitJob", form, ct))
            jobId = submit.RootElement.GetProperty("jobId").GetString()!;

        var deadline = DateTimeOffset.UtcNow + Options.ExtractTimeout;
        while (true)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            using var job = await GetJsonAsync($"{Options.ExtractTaskUrl}/jobs/{jobId}?f=json", ct);
            var status = job.RootElement.GetProperty("jobStatus").GetString();
            if (status == "esriJobSucceeded") break;
            if (status is "esriJobFailed" or "esriJobCancelled" or "esriJobTimedOut")
                throw new DffeException($"DFFE layer extract {jobId} ended with {status}.");
            if (DateTimeOffset.UtcNow > deadline)
                throw new DffeException($"DFFE layer extract {jobId} did not finish within {Options.ExtractTimeout}.");
        }
        using var result = await GetJsonAsync($"{Options.ExtractTaskUrl}/jobs/{jobId}/results/Output_Zip_File?f=json", ct);
        var zipUrl = result.RootElement.GetProperty("value").GetProperty("url").GetString()!;
        return await SendWithRetryAsync(() => new HttpRequestMessage(HttpMethod.Get, zipUrl),
            r => r.Content.ReadAsByteArrayAsync(ct), ct);
    }

    /// <summary>
    /// Write a whole layer as a GeoJSON FeatureCollection in WGS84, page by page. Meant for the smaller layers;
    /// the agriculture, slope and landscape layers hold millions of polygons and are better queried per site.
    /// </summary>
    public async Task<int> ExportLayerAsync(string layerUrl, Stream output, string where = "1=1", CancellationToken ct = default)
    {
        await using var w = new Utf8JsonWriter(output);
        w.WriteStartObject();
        w.WriteString("type", "FeatureCollection");
        w.WriteString("source", layerUrl);
        w.WriteStartArray("features");
        var count = 0;
        for (var offset = 0; ; offset += Options.PageSize)
        {
            using var doc = await PostFormAsync($"{layerUrl}/query", new Dictionary<string, string>
            {
                ["where"] = where, ["outFields"] = "*", ["outSR"] = "4326", ["f"] = "geojson",
                ["resultOffset"] = offset.ToString(),
                ["resultRecordCount"] = Options.PageSize.ToString(),
            }, ct);
            var feats = doc.RootElement.GetProperty("features");
            foreach (var f in feats.EnumerateArray()) { f.WriteTo(w); count++; }
            await w.FlushAsync(ct);
            if (feats.GetArrayLength() < Options.PageSize) break;
        }
        w.WriteEndArray();
        w.WriteEndObject();
        await w.FlushAsync(ct);
        return count;
    }

    /// <summary>Number of features in a layer, to decide between a full export and per-site queries.</summary>
    public async Task<int> CountAsync(string layerUrl, CancellationToken ct = default)
    {
        using var doc = await GetJsonAsync($"{layerUrl}/query?where=1%3D1&returnCountOnly=true&f=json", ct);
        return doc.RootElement.GetProperty("count").GetInt32();
    }

    // ---- http -------------------------------------------------------------------------------------------------

    private Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct) =>
        SendWithRetryAsync(() => new HttpRequestMessage(HttpMethod.Get, url), r => ParseAsync(r, ct), ct);

    private Task<JsonDocument> PostFormAsync(string url, Dictionary<string, string> form, CancellationToken ct) =>
        SendWithRetryAsync(() => new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(form) },
            r => ParseAsync(r, ct), ct);

    private static async Task<JsonDocument> ParseAsync(HttpResponseMessage r, CancellationToken ct)
    {
        var text = await r.Content.ReadAsStringAsync(ct);
        var doc = JsonDocument.Parse(text.TrimStart('﻿'));
        if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var err))
        {
            var msg = err.TryGetProperty("message", out var m) ? m.GetString() : err.ToString();
            doc.Dispose();
            throw new DffeException($"DFFE service error: {msg}");
        }
        return doc;
    }

    private async Task<T> SendWithRetryAsync<T>(Func<HttpRequestMessage> make, Func<HttpResponseMessage, Task<T>> read, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    using var req = make();
                    req.Headers.UserAgent.ParseAdd("Sae.Screening.Dffe/0.1");
                    using var resp = await http.SendAsync(req, ct);
                    if ((int)resp.StatusCode >= 500 && attempt < Options.Retries)
                    {
                        await Task.Delay(Backoff(attempt), ct);
                        continue;
                    }
                    if (!resp.IsSuccessStatusCode)
                        throw new DffeException($"DFFE service answered {(int)resp.StatusCode} for {req.RequestUri}");
                    return await read(resp);
                }
                catch (HttpRequestException e) when (attempt < Options.Retries)
                {
                    _ = e;
                    await Task.Delay(Backoff(attempt), ct);
                }
                catch (TaskCanceledException e) when (!ct.IsCancellationRequested && attempt < Options.Retries)
                {
                    _ = e; // HttpClient timeout
                    await Task.Delay(Backoff(attempt), ct);
                }
            }
        }
        finally { _gate.Release(); }
    }

    private static TimeSpan Backoff(int attempt) => TimeSpan.FromSeconds(2 * (attempt + 1));

    private static async Task<T?> SafeAsync<T>(Func<Task<T>> f, List<string> errors, string what) where T : class
    {
        try { return await f(); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            lock (errors) errors.Add($"{what}: {e.Message}");
            return null;
        }
    }

    private static string Str(JsonElement attrs, string name) =>
        attrs.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";

}
