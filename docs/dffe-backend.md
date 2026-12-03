# DFFE screening tool backend

Action from working session 4 (17 November): find out whether the DFFE data can be reached programmatically, so
the DFFE step does not depend on a person downloading a PDF report per site.

## What we found

The DFFE National Web-based Environmental Screening Tool runs on a public ArcGIS Enterprise 11.1 server. The website
reads everything below without a login, and so can we.

| Service | What it gives |
|---|---|
| `server/rest/services/ScreeningMaps/SolarPV_Sensitivity_Layers/MapServer` | Per theme a "Combined Sensitivity" layer (fields `SENSITIVIT`: Low, Medium, High, Very High; `SENSFEAT`: the reason) plus the source layers |
| `.../SolarPV_Original_Data/MapServer` | The raw data behind the ratings (heritage sites, nests, roosts, aerodromes, slope) |
| `.../General_*`, `.../Wind_*` | The same for the General and Wind methodologies |
| `.../EMF/MapServer/0` | The 15 Environmental Management Frameworks, each with a link to its document |
| `.../Development_Zone/MapServer/0` | REDZ and strategic transmission corridors |
| `ScreenToolConfigService/api/methodology/` | Per methodology the layers, their theme, `UseInReport`, `CanDownload` and a data version (275 on 17 November) |
| `ScreeningGP/ExtractMethodologyLayers` | Clips a methodology theme to a polygon and returns a zip of shapefiles (about 45 s) |
| `ScreenToolReportingService/api/report` | The PDF report. A POST creates a report on their side: not called by this code |

Solar PV has 12 themes: Agriculture, Animal Species, Aquatic Biodiversity, Archaeological and Cultural Heritage,
Avian, Civil Aviation (Solar PV), Defence, Landscape (Solar), Paleontology, Plant Species, RFI, Terrestrial Biodiversity.

## The package: `Sae.Screening.Dffe`

A small client with no dependencies beyond .NET. It only reads.

```csharp
var dffe = new DffeClient(new HttpClient { Timeout = TimeSpan.FromMinutes(3) });
var site = GeoPolygon.FromWkt(state.SiteWkt);            // or FromGeoJson(...)
DffeScreening r = await dffe.ScreenAsync(site);           // "Solar PV" by default

foreach (var t in r.Themes) Console.WriteLine($"{t.Theme}: {t.Rating} ({string.Join("; ", t.Features)})");
foreach (var e in r.Emfs) Console.WriteLine($"{e.Name} {e.DocumentUrl}");
int version = await dffe.GetDataVersionAsync();           // goes up when DFFE republishes its layers
byte[] zip = await dffe.ExtractLayersAsync(site, "Avian Theme");   // shapefiles clipped to the site
await dffe.ExportLayerAsync(layerUrl, File.Create("rivers.geojson")); // a whole (small) layer
```

- **Ratings.** For each theme the highest `SENSITIVIT` of the combined layer that touches the site, with the
  `SENSFEAT` texts at that level: the same table as the summary in the PDF report.
- **Errors.** A theme that fails is listed in `Errors`; the other themes still come back. The workflow marks the
  result `partial` and the Fact-Checker sees it.
- **Load.** At most four calls at a time, retries on 5xx with backoff. One site takes about 45 s.

## In the workflow

`Delegate` (ground mount only): when `Screening:DffeBackendEnabled` is true (default) and the site is a polygon, the
DFFE result comes from the backend. A PDF in `03 DFFE` is still read for the specialist assessments it lists. When the
backend is down, the step falls back to the PDF route as before. The report shows per theme the rating and the reason,
the EMFs with their document links, and the source line with the data version.

## Command line

```
dotnet run --project tools/Sae.Screening.DffeCli -- screen site.geojson [--json out.json]
dotnet run --project tools/Sae.Screening.DffeCli -- emf [site.geojson]
dotnet run --project tools/Sae.Screening.DffeCli -- version
dotnet run --project tools/Sae.Screening.DffeCli -- layers
dotnet run --project tools/Sae.Screening.DffeCli -- extract site.geojson --theme "Avian Theme" --out avian.zip
dotnet run --project tools/Sae.Screening.DffeCli -- export --out ./dffe-layers [--max 400000]
```

## QGIS

Add `https://screening.environment.gov.za/server/rest/services` as an ArcGIS REST Server connection (Layer, Add
Layer, Add ArcGIS REST Server Layer). Every DFFE layer then sits next to the team's own layers.

## Sizes

Solar PV: 107 layers, 53.7 million features. Six layers hold almost all of it (Agriculture combined and Land
Capability 17.8 million each, Landscape combined and Slope Class 7.3 million each, Animal Species 0.8 million twice).
Those are queried per site. The other 101 layers (1.9 million features) can be exported in full with `dffe export`.

## Open

- The specialist assessments per theme come from the gazetted protocols, not from a layer: a rule table, or the PDF.
- Whether the official PDF is required as the record (Gabby). If so, one POST to the reporting service per site.
- Sensitive species may be generalised in the public layers: compare with two or three past reports.
- No published terms of use for the services. Keep the call volume low and cache per site.

Live test (not in CI): `DFFE_LIVE=1 dotnet test tests/Sae.Screening.Dffe.Tests`.
