from langgraph.types import Command

from coordinator.graph import lanes
from specialists.compliance.agent import KycHit
from tests.conftest import CFG, waiting


def start(graph):
    graph.invoke({"screening_id": "1", "events": []}, CFG)


def test_happy_path_waits_for_plan_then_runs_to_done(make, fields):
    graph, fake, sink = make(fields)
    start(graph)
    assert waiting(graph) == "plan_approval"
    assert fake.lanes["1"] == lanes.PLAN_APPROVAL
    assert any("Screening plan v1.docx" in k for k in fake.files)
    assert fake.links["1"]["screening_folder"]["url"].endswith("Test Farm SAE-0001")

    graph.invoke(Command(resume={"approved": True}), CFG)
    state = graph.get_state(CFG).values
    assert fake.lanes["1"] == lanes.DONE
    assert state["compliance"]["status"] == "clear"
    assert set(state["specialist_results"]) >= {"spatial", "dffe_interpreter", "factcheck", "report"}
    assert {r["node"] for r in sink.records} >= {"intake_check", "plan", "compliance_first", "deliver"}
    assert all("latency_ms" in r and r["thread_id"] == "1" for r in sink.records)


def test_rooftop_skips_dffe(make, fields):
    graph, _, _ = make(fields | {"screening_type": "rooftop"})
    start(graph)
    graph.invoke(Command(resume={"approved": True}), CFG)
    assert "dffe_interpreter" not in graph.get_state(CFG).values["specialist_results"]


def test_plan_changes_requested_writes_a_new_version(make, fields):
    graph, fake, _ = make(fields)
    start(graph)
    graph.invoke(Command(resume={"approved": False, "feedback": "add the servitudes"}), CFG)
    assert waiting(graph) == "plan_approval"
    assert any("Screening plan v2.docx" in k for k in fake.files)


def test_missing_information_asks_reps_and_waits(make, fields):
    del fields["company_registration"]
    graph, fake, _ = make(fields)
    start(graph)
    assert waiting(graph) == "missing_info"
    assert fake.lanes["1"] == lanes.MISSING_INFO
    assert "company_registration" in fake.comments[0]["body"]
    assert set(fake.comments[0]["mentions"]) == {"101", "102"}

    fake.items["1"]["fields"]["company_registration"] = "2020/000001/07"
    graph.invoke(Command(resume={"fields": {}}), CFG)
    assert waiting(graph) == "plan_approval"


def test_point_instead_of_polygon_file_is_missing_information(make, fields):
    graph, _fake, _ = make(fields | {"spatial_data": "pin.txt"})
    start(graph)
    assert waiting(graph) == "missing_info"


def test_exclusion_flag_is_a_hard_stop_and_xco_closes(make, fields):
    graph, fake, _ = make(fields | {"company_name": "Highveld Brewery", "activity": "large brewery"})
    start(graph)
    graph.invoke(Command(resume={"approved": True}), CFG)
    assert waiting(graph) == "xco_decision"
    assert fake.lanes["1"] == lanes.ESCALATED
    state = graph.get_state(CFG).values
    assert "specialist_results" not in state  # nothing ran past the flag

    graph.invoke(Command(resume={"decision": "not_compliant"}), CFG)
    assert fake.lanes["1"] == lanes.FINISHED_NOT_COMPLIANT
    assert graph.get_state(CFG).values["outcome"] == "not_compliant"


def test_xco_exception_continues_the_run(make, fields):
    class Sanctioned:
        def check(self, entity):
            return [KycHit(entity.name, "sanctions", "SearchWorks p.2", registration=entity.registration)]

    graph, fake, _ = make(fields, kyc=Sanctioned())
    start(graph)
    graph.invoke(Command(resume={"approved": True}), CFG)
    assert waiting(graph) == "xco_decision"
    graph.invoke(Command(resume={"decision": "exception"}), CFG)
    assert fake.lanes["1"] == lanes.DONE
