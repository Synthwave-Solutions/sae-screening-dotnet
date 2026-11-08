import pytest

from coordinator.audit import MemorySink
from coordinator.clients.connectors import FakeConnectors
from coordinator.graph.builder import build_graph
from coordinator.graph.deps import Deps

FIELDS = {
    "site_id": "SAE-0001", "site_name": "Test Farm", "screening_type": "ground_mount",
    "spatial_data": "test-farm.kml", "footprint": "12 ha", "company_name": "Example Agri (Pty) Ltd",
    "company_registration": "2020/000001/07", "sales_rep": "101", "engineering_rep": "102", "env_rep": "103",
}


@pytest.fixture
def fields():
    return dict(FIELDS)


@pytest.fixture
def make(monkeypatch):
    monkeypatch.setenv("FOUNDRY_RESOURCE", "")  # never call a model in tests

    def _make(fields: dict, kyc=None):
        fake = FakeConnectors(items={"1": {"fields": fields}})
        sink = MemorySink()
        deps = Deps(connectors=fake, audit=sink, **({"kyc": kyc} if kyc else {}))
        return build_graph(deps), fake, sink

    return _make


CFG = {"configurable": {"thread_id": "1"}}


def waiting(graph):
    tasks = graph.get_state(CFG).tasks
    return tasks[0].interrupts[0].value["type"] if tasks and tasks[0].interrupts else None
