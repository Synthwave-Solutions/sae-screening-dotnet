using System.Text;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Checkpointing;
using Sae.Screening.Core.Config;
using Sae.Screening.Core.Llm;
using Sae.Screening.Core.Ports;
using Sae.Screening.Core.Testing;
using Sae.Screening.Spatial;
using Sae.Screening.Workflow;
using Sae.Screening.Workflow.Storage;

namespace Sae.Screening.Tests;

public static class Fixtures
{
    // A ~12 ha polygon near Upington, Northern Cape (lon, lat)
    public static readonly byte[] Kml = Encoding.UTF8.GetBytes("""
        <?xml version="1.0" encoding="UTF-8"?><kml xmlns="http://www.opengis.net/kml/2.2"><Document><Placemark>
        <Polygon><outerBoundaryIs><LinearRing><coordinates>
        21.2500,-28.4500,0 21.2536,-28.4500,0 21.2536,-28.4530,0 21.2500,-28.4530,0 21.2500,-28.4500,0
        </coordinates></LinearRing></outerBoundaryIs></Polygon></Placemark></Document></kml>
        """);

    public static readonly byte[] PointKml = Encoding.UTF8.GetBytes("""
        <?xml version="1.0"?><kml xmlns="http://www.opengis.net/kml/2.2"><Placemark><Point>
        <coordinates>21.25,-28.45,0</coordinates></Point></Placemark></kml>
        """);

    public static Dictionary<string, string> Fields() => new()
    {
        ["site_id"] = "SAE-0001",
        ["site_name"] = "Test Farm",
        ["screening_type"] = "ground_mount",
        ["spatial_data"] = "test-farm.kml",
        ["footprint"] = "12 ha",
        ["company_name"] = "Example Agri (Pty) Ltd",
        ["company_registration"] = "2020/000001/07",
        ["sales_rep"] = "101",
        ["engineering_rep"] = "102",
        ["env_rep"] = "103",
        ["property"] = "Portion 12 of farm Example 345",
        ["servitudes"] = "none known",
        ["infrastructure"] = "carport",
        ["building_age"] = "2015",
        ["contract_type"] = "PPA",
        ["project_description"] = "1 MW ground-mount PV for an agricultural packhouse",
    };
}

/// <summary>A screening world: fake Monday, SharePoint and Slack, a real workflow, file checkpoints in a temp dir.</summary>
public sealed class World : IDisposable
{
    public FakeWorld Fake { get; } = new();
    public ScreeningOptions Options { get; } = new() { XcoEscalationUserId = "555", SlackExcoChannelId = "CEXCO" };
    public MemoryAudit Audit { get; } = new();
    public ScreeningRunner Runner { get; }
    public DirectoryInfo Dir { get; } = Directory.CreateTempSubdirectory("screening-");
    public const string Item = "1";
    private FileSystemJsonCheckpointStore _store;

    public World(Dictionary<string, string>? fields = null, byte[]? siteFile = null, ILayerSource? layers = null, ILlm? llm = null)
    {
        Fake.Items[Item] = new MondayItem(Item, "Test Farm", "b1", fields ?? Fixtures.Fields());
        Fake.ItemFiles[Item] = new() { ["spatial_data"] = new NamedFile("test-farm.kml", siteFile ?? Fixtures.Kml) };
        var deps = new Deps(Fake.AsConnectors(), Options, llm ?? new NoLlm(), layers, Audit);
        _store = new FileSystemJsonCheckpointStore(Dir);
        Runner = new ScreeningRunner(deps, CheckpointManager.CreateJson(_store), new FileScreeningIndex(Dir.FullName));
    }

    /// <summary>A fresh runner on the same checkpoints after the first process let go: a resume after a restart.</summary>
    public ScreeningRunner Restarted()
    {
        _store.Dispose();
        _store = new FileSystemJsonCheckpointStore(Dir);
        return new(new Deps(Fake.AsConnectors(), Options, new NoLlm(), null, Audit),
                   CheckpointManager.CreateJson(_store), new FileScreeningIndex(Dir.FullName));
    }

    public string Lane => Fake.LanesByItem.GetValueOrDefault(Item, "");

    public void Dispose() { _store.Dispose(); try { Dir.Delete(true); } catch (IOException) { } }
}
