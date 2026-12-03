using System.Text.Json;
using Sae.Screening.Dffe;

// dffe: command line for the DFFE screening backend.
//   dffe screen <site.geojson|site.wkt> [--methodology "Solar PV"] [--json out.json]
//   dffe emf [site.geojson]
//   dffe version [--methodology "Solar PV"]
//   dffe layers [--methodology "Solar PV"]          list layers with feature counts
//   dffe extract <site.geojson> --theme "Avian Theme" [--out extract.zip]
//   dffe export --methodology "Solar PV" --out <dir> [--max 400000]

var argv = args.ToList();
if (argv.Count == 0) { Usage(); return 1; }
string? Opt(string name, string? def = null)
{
    var i = argv.IndexOf(name);
    return i >= 0 && i + 1 < argv.Count ? argv[i + 1] : def;
}
var methodology = Opt("--methodology", "Solar PV")!;
using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
var dffe = new DffeClient(http);
var cmd = argv[0];

try
{
    switch (cmd)
    {
        case "screen":
        {
            var site = LoadSite(argv[1]);
            var r = await dffe.ScreenAsync(site, methodology);
            Console.WriteLine(r.Source);
            foreach (var t in r.Themes)
                Console.WriteLine($"  {t.Theme,-45} {t.Rating,-10} {string.Join("; ", t.Features.Take(4))}");
            Console.WriteLine($"  EMF: {(r.Emfs.Count == 0 ? "none" : string.Join(", ", r.Emfs.Select(e => e.Name)))}");
            Console.WriteLine($"  Development zones: {(r.DevelopmentZones.Count == 0 ? "none" : string.Join(", ", r.DevelopmentZones))}");
            foreach (var e in r.Errors) Console.WriteLine($"  ERROR {e}");
            if (Opt("--json") is { } jsonOut)
                await File.WriteAllTextAsync(jsonOut, JsonSerializer.Serialize(r, new JsonSerializerOptions { WriteIndented = true }));
            return r.Errors.Count == 0 ? 0 : 2;
        }
        case "emf":
        {
            var site = argv.Count > 1 && !argv[1].StartsWith("--") ? LoadSite(argv[1]) : null;
            foreach (var e in await dffe.GetEmfsAsync(site)) Console.WriteLine($"{e.Name} | {e.DocumentUrl}");
            return 0;
        }
        case "version":
            Console.WriteLine(await dffe.GetDataVersionAsync(methodology));
            return 0;
        case "layers":
        {
            var m = await dffe.GetMethodologyAsync(methodology);
            foreach (var l in m.Layers.Where(l => l.UseInReport || l.Name.EndsWith("Combined Sensitivity")))
            {
                var url = $"{m.RelativeMapServiceUrl}/{l.AgsLayerId}";
                Console.WriteLine($"{await dffe.CountAsync(url),10}  {l.ThemeName} / {l.Name}  {url}");
            }
            return 0;
        }
        case "extract":
        {
            var site = LoadSite(argv[1]);
            var theme = Opt("--theme") ?? throw new ArgumentException("--theme is required, for example \"Avian Theme\"");
            var zip = await dffe.ExtractLayersAsync(site, theme, methodology);
            var outPath = Opt("--out", "dffe_extract.zip")!;
            await File.WriteAllBytesAsync(outPath, zip);
            Console.WriteLine($"{outPath} ({zip.Length / 1024} KB)");
            return 0;
        }
        case "export":
        {
            var dir = Opt("--out") ?? throw new ArgumentException("--out <dir> is required");
            var max = int.Parse(Opt("--max", "400000")!);
            Directory.CreateDirectory(dir);
            var m = await dffe.GetMethodologyAsync(methodology);
            foreach (var l in m.Layers.Where(l => l.UseInReport || l.Name.EndsWith("Combined Sensitivity")))
            {
                var url = $"{m.RelativeMapServiceUrl}/{l.AgsLayerId}";
                var path = Path.Combine(dir, Slug($"{l.ThemeName}__{l.Name}") + ".geojson");
                if (File.Exists(path)) { Console.WriteLine($"skip      {path}"); continue; }
                var count = await dffe.CountAsync(url);
                if (count > max) { Console.WriteLine($"too big   {l.Name} ({count:N0}): query per site"); continue; }
                await using (var fs = File.Create(path + ".part"))
                    await dffe.ExportLayerAsync(url, fs);
                File.Move(path + ".part", path, true);
                Console.WriteLine($"{count,9:N0} {path}");
            }
            return 0;
        }
        default:
            Usage();
            return 1;
    }
}
catch (Exception e) when (e is DffeException or ArgumentException or IOException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

static GeoPolygon LoadSite(string path)
{
    var text = File.ReadAllText(path).Trim();
    return text.StartsWith('{') ? GeoPolygon.FromGeoJson(text) : GeoPolygon.FromWkt(text);
}

static string Slug(string s) =>
    string.Concat(s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-')).Replace("--", "-").Trim('-');

static void Usage() => Console.WriteLine("""
    dffe screen <site.geojson|site.wkt> [--methodology "Solar PV"] [--json out.json]
    dffe emf [site.geojson]
    dffe version [--methodology "Solar PV"]
    dffe layers [--methodology "Solar PV"]
    dffe extract <site.geojson> --theme "Avian Theme" [--out extract.zip]
    dffe export --out <dir> [--methodology "Solar PV"] [--max 400000]
    """);
