# DFFE tool and .NET integration

South Africa’s Department of Forestry, Fisheries and the Environment (DFFE) publishes environmental screening layers through its National Web-based Environmental Screening Tool. This client intersects a site boundary with those layers. For each theme it returns the highest sensitivity and the features that caused that rating. It also returns intersecting Environmental Management Frameworks (EMFs), their document links, development zones and the data version used. Open the same site in the [official DFFE Screening Tool](https://screening.environment.gov.za/screeningtool/) to compare results or obtain an official PDF.

## Run the tool

Install the .NET 10 SDK. The CLI needs outbound HTTPS access to `screening.environment.gov.za`. DFFE queries use the public services without an API key. The commands below use Bash and a small illustrative polygon near Upington. Replace it with the actual site boundary for a project.

```bash
git clone --branch dffe-v1.5 --depth 1 https://github.com/Synthwave-Solutions/sae-screening-dotnet.git
cd sae-screening-dotnet
dotnet test tests/Sae.Screening.Dffe.Tests -c Release
dotnet run --project tools/Sae.Screening.DffeCli -- version
echo 'POLYGON ((21.20 -28.45, 21.21 -28.45, 21.21 -28.46, 21.20 -28.46, 21.20 -28.45))' > site.wkt
dotnet run --project tools/Sae.Screening.DffeCli -- screen site.wkt --methodology "Solar PV" --json result.json
```

`version` prints the current Solar PV **data** version. The screening prints a source line, ratings by theme, EMFs and zones. The JSON includes the query timestamp and error list. Exit code 0 means the CLI completed the screening without reported errors. Exit code 2 means partial results were written. Inspect `Errors` and retry affected queries before relying on the result. For other nonzero exits, inspect stderr and verify the input, network and methodology.

Use WGS84 (EPSG:4326), longitude first, latitude second. The reader accepts WKT Polygon/MultiPolygon and GeoJSON Polygon/MultiPolygon, including polygon features and feature collections. Use the site footprint for a point location. A missing theme or failed lookup needs review before drawing a conclusion about sensitivity.

## Install the library

The release supplies the NuGet package **Sae.Screening.Dffe 0.1.0** for **net10.0**. Its runtime dependencies are part of .NET. To try it from an empty directory, create a console application and register the downloaded package as a local NuGet source. Run the same package-add command in your existing .NET 10 project to integrate it there.

```bash
dotnet new console -n DffeExample -f net10.0
cd DffeExample
mkdir -p packages
curl -fL https://github.com/Synthwave-Solutions/sae-screening-dotnet/releases/download/dffe-v1.5/Sae.Screening.Dffe.0.1.0.nupkg -o packages/Sae.Screening.Dffe.0.1.0.nupkg
dotnet new nugetconfig
dotnet nuget add source "$PWD/packages" --name DffeRelease --configfile nuget.config
dotnet add package Sae.Screening.Dffe --version 0.1.0 --source "$PWD/packages"
```

If your project already has a NuGet configuration, add the source to that configuration. For team builds, upload the release package to your organisation’s NuGet feed, configure that feed for developer machines and CI, and pin the same version. The local example uses an absolute package folder on one machine.

To maintain the library as source instead, check out the same release alongside your application and reference its project from the consuming project directory (adjust the relative path to match your layout).

```bash
dotnet add reference ../sae-screening-dotnet/src/Sae.Screening.Dffe/Sae.Screening.Dffe.csproj
```

### Screen a polygon from C#

Replace the console application's `Program.cs` with the following code and run `dotnet run`. A web service can reuse one client across requests and pass its request cancellation token into `ScreenAsync`.

```csharp
using Sae.Screening.Dffe;

using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
var client = new DffeClient(http);
var site = GeoPolygon.FromWkt(
    "POLYGON ((21.20 -28.45, 21.21 -28.45, 21.21 -28.46, 21.20 -28.46, 21.20 -28.45))");
using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(5));
var result = await client.ScreenAsync(site, "Solar PV", deadline.Token);

Console.WriteLine(result.Source);
foreach (var theme in result.Themes)
    Console.WriteLine($"{theme.Theme}: {theme.Rating} ({string.Join(", ", theme.Features)})");
foreach (var error in result.Errors)
    Console.Error.WriteLine(error);
return result.Errors.Count == 0 ? 0 : 2;
```

Persist the methodology, data version, query time and errors with the screening. A methodology lookup failure can throw before a result exists. In a service, handle cancellation and service failures separately from a completed screening with partial data. The reference workflow uses an available DFFE PDF as a fallback and reads its specialist-assessment list. The library itself returns layer findings.

For QGIS, layer extraction, GeoJSON export and the workflow’s PDF handling, see the [DFFE backend reference at v1.5](https://github.com/Synthwave-Solutions/sae-screening-dotnet/blob/dffe-v1.5/docs/dffe-backend.md).
