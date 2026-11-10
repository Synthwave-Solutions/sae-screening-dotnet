import pytest

from coordinator.audit import MemorySink
from coordinator.clients.connectors import FakeConnectors
from coordinator.graph.builder import build_graph
from coordinator.graph.deps import Deps

# A ~12 ha polygon near Upington, Northern Cape (lon, lat)
KML = b"""<?xml version="1.0" encoding="UTF-8"?><kml xmlns="http://www.opengis.net/kml/2.2"><Document><Placemark>
<Polygon><outerBoundaryIs><LinearRing><coordinates>
21.2500,-28.4500,0 21.2536,-28.4500,0 21.2536,-28.4530,0 21.2500,-28.4530,0 21.2500,-28.4500,0
</coordinates></LinearRing></outerBoundaryIs></Polygon></Placemark></Document></kml>"""

POINT_KML = b"""<?xml version="1.0"?><kml xmlns="http://www.opengis.net/kml/2.2"><Placemark><Point>
<coordinates>21.25,-28.45,0</coordinates></Point></Placemark></kml>"""

FIELDS = {
    "site_id": "SAE-0001", "site_name": "Test Farm", "screening_type": "ground_mount",
    "spatial_data": "test-farm.kml", "footprint": "12 ha", "company_name": "Example Agri (Pty) Ltd",
    "company_registration": "2020/000001/07", "sales_rep": "101", "engineering_rep": "102", "env_rep": "103",
    "property": "Portion 12 of farm Example 345", "servitudes": "none known",
    "infrastructure": "carport", "building_age": "2015",
    "contract_type": "PPA", "project_description": "1 MW ground-mount PV for an agricultural packhouse",
}


@pytest.fixture
def fields():
    return dict(FIELDS)


@pytest.fixture
def make(monkeypatch):
    monkeypatch.setenv("FOUNDRY_RESOURCE", "")  # never call a model in tests

    def _make(fields: dict, kyc=None, site_file=("test-farm.kml", KML), layers=None, catalogue=None, dffe_pdf=None):
        item = {"fields": fields, "files": {"spatial_data": site_file} if site_file else {}}
        fake = FakeConnectors(items={"1": item}, layers=layers, catalogue=catalogue)
        if dffe_pdf:
            fake.files[f"Environmental Screenings/{fields['site_name']} {fields['site_id']}/03 DFFE/dffe.pdf"] = dffe_pdf
        sink = MemorySink()
        deps = Deps(connectors=fake, audit=sink, **({"kyc": kyc} if kyc else {}))
        return build_graph(deps), fake, sink

    return _make


CFG = {"configurable": {"thread_id": "1"}}


def waiting(graph):
    tasks = graph.get_state(CFG).tasks
    return tasks[0].interrupts[0].value["type"] if tasks and tasks[0].interrupts else None
