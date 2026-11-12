using System.Text;

namespace Sae.Screening.Spatial.Tests;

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
        ["project_description"] = "1 MW ground-mount PV for a packhouse",
    };
}
