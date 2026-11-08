"""Run one test screening end to end in memory: the two approval gates, then done. No Azure, no Monday.

    uv run python -m scripts.demo_run
"""
from langgraph.types import Command

from coordinator.audit import MemorySink
from coordinator.clients.connectors import FakeConnectors
from coordinator.graph.builder import build_graph
from coordinator.graph.deps import Deps
from tests.conftest import KML

ITEM = {
    "files": {"spatial_data": ("test-farm.kml", KML)},
    "fields": {
        "site_id": "SAE-0001", "site_name": "Test Farm", "screening_type": "ground_mount",
        "spatial_data": "test-farm.kml", "footprint": "12 ha", "company_name": "Example Agri (Pty) Ltd",
        "company_registration": "2020/000001/07", "sales_rep": "101", "engineering_rep": "102", "env_rep": "103",
        "property": "Portion 12 of farm Example 345", "servitudes": "none known",
    }
}


def main() -> None:
    fake = FakeConnectors(items={"1": ITEM})
    graph = build_graph(Deps(connectors=fake, audit=MemorySink()))
    cfg = {"configurable": {"thread_id": "1"}}

    graph.invoke({"screening_id": "1", "events": []}, cfg)
    print("waiting:", graph.get_state(cfg).tasks[0].interrupts[0].value["type"])
    graph.invoke(Command(resume={"approved": True}), cfg)
    state = graph.get_state(cfg).values
    print("lane:", fake.lanes["1"])
    for e in state["events"]:
        print(" ", e)
    for c in fake.comments:
        print("comment:", c["body"].splitlines()[0])


if __name__ == "__main__":
    main()
