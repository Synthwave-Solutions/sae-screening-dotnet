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
    assert 10 < state["site_area_ha"] < 14 and state["site_crs"] == "EPSG:32734"
    assert any(k.endswith("01 Request/test-farm.kml") for k in fake.files)
    assert any(k.endswith("05 Report/Screening report (draft).docx") for k in fake.files)
    assert state["outcome"] == "conditional"  # spatial has not run: a human must look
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
    assert set(fake.comments[0]["mentions"]) == {"101", "103"}  # R-009: KYC data from sales; the env rep informed
    assert "From sales: company_registration" in fake.comments[0]["body"]

    fake.items["1"]["fields"]["company_registration"] = "2020/000001/07"
    graph.invoke(Command(resume={"fields": {}}), CFG)
    assert waiting(graph) == "plan_approval"


def test_point_instead_of_polygon_file_is_missing_information(make, fields):
    from tests.conftest import POINT_KML

    graph, fake, _ = make(fields, site_file=("pin.kml", POINT_KML))
    start(graph)
    assert waiting(graph) == "missing_info"
    assert "polygon" in fake.comments[0]["body"]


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


def test_full_run_with_layers_flags_the_wetland_for_gabby(make, fields):
    import copy

    from shapely.geometry import box

    from specialists.intake_triage.agent import parse_kml, to_metric
    from specialists.spatial.runner import load_catalogue
    from tests.conftest import KML

    site, _ = to_metric(parse_kml(KML))
    _, miny, maxx, maxy = site.bounds
    wetland = box(maxx + 150, miny, maxx + 250, maxy)  # 150 m east of the site
    cat = copy.deepcopy(load_catalogue())
    for e in cat["layers"]:
        e.update(buffer_m=500, hit_rule="flag" if e["id"] == "wetlands" else "note",
                 source="SANBI test", source_date="2026", attribute="type", rooftop="applies")
    layers = {e["id"]: [] for e in cat["layers"]} | {"wetlands": [(wetland, {"type": "seep"})]}

    graph, fake, _ = make(fields, layers=layers, catalogue=cat)
    start(graph)
    graph.invoke(Command(resume={"approved": True}), CFG)
    state = graph.get_state(CFG).values
    spatial = state["specialist_results"]["spatial"]
    w = next(f for f in spatial["findings"] if f["layer"] == "Wetlands")
    assert w["result"] == "buffer_hit" and abs(w["distance_m"] - 150) < 1
    assert state["specialist_results"]["factcheck"]["status"] == "pass"
    assert state["outcome"] == "conditional"
    assert any("Wetlands" in r for r in state["outcome_reasons"])
    assert "The decision is yours" in fake.comments[-1]["body"]


# ---- session 3: Compliance & KYC with the EXCO Slack channel ------------------------------------------
def _flagged_run(make, fields, **kw):
    graph, fake, _ = make(fields | {"company_name": "Highveld Brewery", "activity": "large brewery"}, **kw)
    start(graph)
    graph.invoke(Command(resume={"approved": True}), CFG)
    return graph, fake


def test_flag_goes_to_monday_and_the_exco_channel_with_the_document(make, fields, monkeypatch):
    from coordinator.config import get_settings

    monkeypatch.setattr(get_settings(), "xco_escalation_user_id", "555")
    graph, fake = _flagged_run(make, fields)
    assert waiting(graph) == "xco_decision" and fake.lanes["1"] == lanes.FLAGGED
    flag_note = next(c for c in fake.comments if "FLAG" in c["body"])
    assert flag_note["mentions"] == ["555"]
    post = next(m for m in fake.slack if m["kind"] == "flag")
    assert "*Contract:* PPA" in post["text"] and "packhouse" in post["text"] and "Highveld Brewery" in post["text"]
    assert any(m["kind"] == "file" and m["filename"] == "Compliance and KYC check.docx" for m in fake.slack)
    state = graph.get_state(CFG).values
    assert "findings" not in state["compliance"] and state["compliance"]["slack"]["ts"] == post["ts"]
    assert fake.links["1"]["compliance_check"]["url"].endswith("04 Compliance/Compliance and KYC check.docx")


def test_exco_okay_in_slack_is_logged_with_grounds_and_the_run_continues(make, fields):
    import io

    from docx import Document

    graph, fake = _flagged_run(make, fields)
    graph.invoke(Command(resume={"decision": "exception", "by": "EXCO member", "at": "2026-11-10T15:00",
                                 "grounds": "Go ahead: the brewery is a tenant, not the client", "channel": "slack"}), CFG)
    assert fake.lanes["1"] == lanes.DONE
    log = next(c["body"] for c in fake.comments if c["body"].__contains__("EXCO decision"))
    assert "exception granted, by EXCO member" in log and "tenant, not the client" in log
    assert any(m["kind"] == "reply" and "continues" in m["text"] for m in fake.slack)
    doc = fake.files[next(k for k in fake.files if k.endswith("Compliance and KYC check.docx"))]
    assert Document(io.BytesIO(doc)).tables[-1].rows[1].cells[1].text == "EXCO member"


def test_slack_down_falls_back_to_monday(make, fields):
    graph, fake, _ = make(fields | {"company_name": "Highveld Brewery"})

    def boom(*a, **k):
        raise RuntimeError("slack down")

    fake.slack_post_flag = boom
    start(graph)
    graph.invoke(Command(resume={"approved": True}), CFG)
    assert waiting(graph) == "xco_decision"
    assert any("Could not post in the EXCO Slack channel" in c["body"] for c in fake.comments)


def test_annexure_a_is_read_from_sharepoint(make, fields, monkeypatch):
    from coordinator.config import get_settings

    monkeypatch.setattr(get_settings(), "annexure_a_path", "Environmental Screenings/Annexure A.yaml")
    graph, fake, _ = make(fields)
    fake.files["Environmental Screenings/Annexure A.yaml"] = (
        b"name: Annexure A\nversion: '2026-10'\ncriteria:\n  - {id: A3, text: Packhouses, keywords: [packhouse]}\n")
    start(graph)
    graph.invoke(Command(resume={"approved": True}), CFG)
    state = graph.get_state(CFG).values
    assert state["compliance"]["list_versions"] == {"Annexure A": "2026-10"} and waiting(graph) == "xco_decision"


def test_searchworks_report_in_the_folder_is_read(make, fields):
    graph, fake, _ = make(fields)
    fake.searchworks_reports["2020/000001/07"] = ("SearchWorks 2020000001.txt", b"Example Agri: sanctions listing found")
    start(graph)
    graph.invoke(Command(resume={"approved": True}), CFG)
    assert waiting(graph) == "xco_decision"
    assert any(k.endswith("04 Compliance/SearchWorks 2020000001.txt") for k in fake.files)


def test_exco_poll_job_resumes_from_the_thread(make, fields):
    from coordinator.jobs import exco_poll

    graph, fake = _flagged_run(make, fields)
    ts = graph.get_state(CFG).values["compliance"]["slack"]["ts"]
    fake.slack_threads[ts] = [{"ts": ts, "bot_id": "B1", "text": "flag"},
                              {"ts": "1700000100.1", "user": "U_EXCO", "text": "Not compliant, funder excludes it"}]

    def waiting_for(i):
        return waiting(graph)

    def value(user, text, ts):
        from coordinator import commands
        d = commands.parse_exco(text)
        return {"decision": d, "by": user, "at": ts, "grounds": text, "channel": "slack"} if d else None

    out = exco_poll.run(graph, fake, waiting_for, value,
                        lambda i, v: graph.invoke(Command(resume=v), CFG), lanes.FLAGGED)
    assert out["resumed"] == ["1"] and fake.lanes["1"] == lanes.FINISHED_NOT_COMPLIANT


def test_monitoring_rechecks_only_opted_in_clients(make, fields):
    from coordinator.config import get_settings
    from coordinator.jobs import monitoring

    _, fake, _ = make(fields | {"monitor_client": "yes", "proposal_status": "won", "company_name": "Big Brewery"})
    fake.items["2"] = {"fields": fields | {"monitor_client": "no"}}
    out = monitoring.run(fake, get_settings())
    assert out == {"checked": ["1"], "flagged": ["1"]}
    assert any(m["kind"] == "flag" and m["text"].startswith("*Monitoring*") for m in fake.slack)
