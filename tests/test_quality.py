"""The quality round ported from the C# main branch (c62d4ab, a22e5c2): replies, who may answer, auth, failures,
compliance, privacy, intake, paths and the jobs."""
from datetime import UTC, datetime, timedelta
from types import SimpleNamespace

import pytest
from fastapi.testclient import TestClient
from langgraph.types import Command

from connectors import paths
from coordinator import commands
from coordinator.clients.connectors import FakeConnectors, signed
from specialists.compliance import agent
from specialists.compliance.agent import Entity, KycHit, run
from specialists.compliance.privacy import contains_personal_data, redact
from specialists.compliance.searchworks import keyword_scan
from specialists.intake_triage import agent as intake
from tests.conftest import CFG, POINT_KML, waiting


@pytest.fixture
def app(monkeypatch, make):
    """The FastAPI app wired to a fresh graph over FakeConnectors; returns (module, client, factory)."""
    monkeypatch.setenv("CONNECTORS_MODE", "fake")
    import coordinator.app as appmod

    monkeypatch.setattr(appmod.settings, "jobs_token", "t")
    appmod.errors.clear()
    appmod.last_issue.clear()

    def wire(fields):
        graph, fake, _sink = make(fields)
        monkeypatch.setattr(appmod, "graph", graph)
        monkeypatch.setattr(appmod, "connectors", signed(fake))
        return graph, fake

    return appmod, TestClient(appmod.app), wire


def _comment(client, text, user):
    return client.post("/webhooks/monday", json={"event": {"type": "create_update", "pulseId": "1",
                                                            "textBody": text, "userId": user}}).json()


# 1. Replies: negation aware

@pytest.mark.parametrize("text,approved", [
    ("Approved, go ahead", True), ("no problem, go ahead", True), ("No issues, approved", True),
    ("Not approved", False), ("Don't proceed yet", False), ("No, add the servitudes", False),
    ("Hold on, the footprint is wrong", False), ("I do not approve", False),
])
def test_plan_reply_reads_negations(text, approved):
    assert commands.parse_plan(text)["approved"] is approved


@pytest.mark.parametrize("text,decision", [
    ("No problem, go ahead", "exception"), ("No objection from me", "exception"), ("I don't approve", "not_compliant"),
    ("not okay", "not_compliant"), ("cannot proceed", "not_compliant"),
])
def test_exco_reply_reads_negations(text, decision):
    assert commands.parse_exco(text) == decision


# 2. The agent's own comments

def test_agent_comments_are_marked_and_never_parsed():
    fake = FakeConnectors(items={"1": {"fields": {}, "files": {}}})
    signed(fake).comment("1", "Approved")
    body = fake.comments[0]["body"]
    assert body.startswith(commands.AGENT_MARKER) and commands.is_agent(body)
    assert commands.parse("plan_approval", body) is None
    assert commands.parse("xco_decision", f"{commands.AGENT_MARKER} XCO: exception granted") is None
    assert commands.sign(body) == body  # never signed twice


def test_webhook_ignores_the_agents_own_comment(app, fields):
    _appmod, client, wire = app
    graph, _ = wire(fields)
    graph.invoke({"screening_id": "1", "events": []}, CFG)
    assert _comment(client, f"{commands.AGENT_MARKER} Approved", "103")["ignored"] == "the agent's own comment"
    assert waiting(graph) == "plan_approval"


# 3. Who may answer

def test_only_the_env_rep_approves_the_plan(app, fields):
    appmod, client, wire = app
    graph, _fake = wire(fields)
    graph.invoke({"screening_id": "1", "events": []}, CFG)
    assert appmod.pending("1")["allowed"] == ["103"]
    assert "may not answer" in _comment(client, "Approved", "101")["ignored"]
    assert waiting(graph) == "plan_approval"
    assert _comment(client, "Approved", "103")["resumed"] == "1"
    assert waiting(graph) != "plan_approval"


def test_xco_decision_is_limited_to_the_named_approvers(monkeypatch):
    from coordinator.config import Settings

    s = Settings(xco_escalation_user_id="900", monday_exco_approver_ids="901, 902")
    assert s.monday_exco_approvers == ["900", "901", "902"]


# 4. Auth

def test_monday_webhook_fails_closed_without_a_signing_secret(app, monkeypatch):
    appmod, client, _ = app
    monkeypatch.setattr(appmod.settings, "connectors_mode", "http")
    monkeypatch.setattr(appmod.settings, "monday_signing_secret", "")
    event = {"event": {"type": "create_pulse", "pulseId": "1", "boardId": "9"}}
    assert client.post("/webhooks/monday", json=event).status_code == 401
    assert client.post("/webhooks/monday", json={"challenge": "c"}).json() == {"challenge": "c"}


def test_oauth_callback_checks_the_state_cookie(app, monkeypatch):
    appmod, client, _ = app
    monkeypatch.setenv("MONDAY_CLIENT_ID", "cid")
    monkeypatch.setattr(appmod.settings, "public_url", "http://testserver")
    r = client.get("/oauth/monday/start", follow_redirects=False)
    state = r.cookies.get("monday_oauth_state")
    assert r.status_code in (302, 307) and state and f"state={state}" in r.headers["location"]
    client.cookies.clear()
    assert client.get(f"/oauth/monday/callback?code=x&state={state}").status_code == 400  # no cookie
    client.cookies.set("monday_oauth_state", "other")
    assert client.get(f"/oauth/monday/callback?code=x&state={state}").status_code == 400  # wrong cookie


def test_screening_state_needs_the_jobs_token(app, fields):
    _appmod, client, wire = app
    graph, _ = wire(fields)
    graph.invoke({"screening_id": "1", "events": []}, CFG)
    assert client.get("/screenings/1").status_code == 401
    assert client.get("/screenings/1", headers={"Authorization": "Bearer wrong"}).status_code == 401
    r = client.get("/screenings/1", headers={"Authorization": "Bearer t"}).json()
    assert r["waiting_for"] == "plan_approval" and r["error"] is None


# 5. Compliance

def test_issue_line_has_categories_and_counts_only():
    out = run([Entity("client", "Highveld Brewery", "2019/1/07", "brewing")])
    issue = agent.public_summary(out)["issue"]
    assert issue.startswith("1 flag") and "exclusion" in issue and "Details in the check document" in issue
    assert "Highveld" not in issue and "2019/1/07" not in issue


def test_registration_numbers_compare_by_number_groups():
    assert agent.norm_registration("2020/000002/07") == agent.norm_registration("2020/2/07")
    assert agent.norm_registration("2020 2 07") == agent.norm_registration("2020/2/07")
    assert agent.norm_registration("2020/2/06") != agent.norm_registration("2020/2/07")


def test_research_text_is_never_matched_against_the_exclusion_list(fields):
    project = agent.project_from_fields(fields)
    assert "brewery" not in project.as_text(include_research=False)


def test_no_record_clears_its_own_line_not_the_page():
    page = "Judgments: No record found.\nSanctions: listed on OFAC since 2021"
    hits = keyword_scan([page], "Acme", "sw.pdf")
    assert [h.category for h in hits] == ["sanctions"]
    assert keyword_scan(["Judgments: No record found.\nSanctions: No record found."], "Acme", "sw.pdf") == []


def test_unmatched_report_names_still_reach_the_client(fields):
    from specialists.compliance.service import ReportKyc, norm_name

    assert norm_name("ACME Solar (Pty) Ltd.") == norm_name("Acme Solar Pty Ltd")
    rk = ReportKyc(None, "f", [Entity("client", "Acme Solar (Pty) Ltd", "2020/2/07")])
    rk._hits = [KycHit("Jan Botha", "sanctions", "SW p.1")]
    found = rk.check(Entity("client", "Acme Solar (Pty) Ltd", "2020/2/07"))
    assert found and "not matched to the client by name" in found[0].summary


def test_monitoring_skips_active_screenings_and_does_not_repeat_an_issue(monkeypatch):
    from coordinator.config import Settings
    from coordinator.jobs import monitoring

    item = {"fields": {"site_name": "Brew", "site_id": "S1", "company_name": "Highveld Brewery",
                       "company_registration": "2019/1/07", "industry": "brewing", "monitor_client": "yes"},
            "files": {}}
    fake = FakeConnectors(items={"1": item})
    s = Settings()
    assert monitoring.run(fake, s, status=lambda i: (True, None)) == {"checked": [], "flagged": []}
    seen = {}
    first = monitoring.run(fake, s, status=lambda i: (False, seen.get(i)), remember=seen.__setitem__)
    assert first["flagged"] == ["1"] and any("monitoring" in k for k in fake.files)
    again = monitoring.run(fake, s, status=lambda i: (False, seen.get(i)), remember=seen.__setitem__)
    assert again == {"checked": ["1"], "flagged": []}


# 6. Privacy

@pytest.mark.parametrize("text", [
    "ID 8001015009087", "ID 800101 5009 087", "call +27 82 123 4567", "call 082 123 4567", "tel (021) 555 1234",
    "mail jan@example.co.za",
])
def test_personal_data_in_common_formats_is_redacted(text):
    assert contains_personal_data(text)
    assert not contains_personal_data(redact(text))


def test_an_id_number_must_pass_the_luhn_check():
    assert not contains_personal_data("order 8001015009088")


# 7. Intake

def test_contract_type_and_description_do_not_block(fields):
    del fields["contract_type"], fields["project_description"]
    out = intake.check(fields, None)
    assert not any(m.startswith(("contract_type", "project_description")) for m in out["missing"])


def test_a_point_is_fine_for_a_rooftop(fields):
    out = intake.check(fields | {"screening_type": "rooftop"}, ("roof.kml", POINT_KML))
    assert out["missing"] == [] and out["site_geojson"]["type"] == "Point" and out["crs"]


def test_an_invalid_polygon_is_missing_information(fields):
    bowtie = (b'<kml xmlns="http://www.opengis.net/kml/2.2"><Placemark><Polygon><outerBoundaryIs><LinearRing>'
              b"<coordinates>21.25,-28.45 21.26,-28.46 21.26,-28.45 21.25,-28.46 21.25,-28.45</coordinates>"
              b"</LinearRing></outerBoundaryIs></Polygon></Placemark></kml>")
    out = intake.check(fields, ("bow.kml", bowtie))
    assert any("not valid" in m for m in out["missing"])
    broken = intake.check(fields, ("x.kml", (b"<kml><Polygon><coordinates>21.25,-28.45 21.26,-28.46</coordinates>"
                                          b"</Polygon></kml>")))
    assert any(m.startswith("spatial_data (") for m in broken["missing"])


# 8. Assignment wait

def test_screening_waits_for_the_env_rep_and_the_column_change_resumes_it(app, fields):
    _appmod, client, wire = app
    del fields["env_rep"]
    graph, fake = wire(fields)
    graph.invoke({"screening_id": "1", "events": []}, CFG)
    assert waiting(graph) == "assignment"
    assert not any("Screening plan" in k for k in fake.files)
    fake.items["1"]["fields"]["env_rep"] = "103"
    other = {"event": {"type": "change_column_value", "pulseId": "1", "columnId": "status"}}
    assert client.post("/webhooks/monday", json=other).json()["ignored"] == "change_column_value"
    event = {"event": {"type": "change_column_value", "pulseId": "1", "columnId": "env_rep", "userId": "7"}}
    assert client.post("/webhooks/monday", json=event).json()["resumed"] == "1"
    assert waiting(graph) == "plan_approval"


# 9. Failures and retry

def test_a_failure_is_commented_and_the_retry_continues_from_the_checkpoint(app, fields):
    appmod, client, wire = app
    _graph, fake = wire(fields)
    fake.fail_uploads_containing = "Screening plan"
    appmod.start("1", "9")
    assert "HTTPError" in appmod.errors["1"]
    assert any("The screening stopped" in c["body"] for c in fake.comments)
    fake.fail_uploads_containing = None
    folders = sum(1 for c in fake.comments if "Screening started" in c["body"])
    r = client.post("/jobs/retry/1", headers={"Authorization": "Bearer t"}).json()
    assert r["error"] is None and r["waiting_for"] == "plan_approval"
    assert sum(1 for c in fake.comments if "Screening started" in c["body"]) == folders  # not repeated
    assert client.post("/jobs/retry/1").status_code == 401


def test_a_spatial_error_is_a_finding_not_a_stop(make, fields):
    graph, fake, _ = make(fields)

    def boom(*a, **k):
        raise RuntimeError("model server down")

    fake.run_spatial_model = boom
    graph.invoke({"screening_id": "1", "events": []}, CFG)
    graph.invoke(Command(resume={"approved": True}), CFG)
    spatial = graph.get_state(CFG).values["specialist_results"]["spatial"]
    assert spatial["status"] == "error" and spatial["findings"][0]["needs_human"]


# 10. SharePoint names and paths

def test_names_and_paths_are_safe():
    assert paths.safe_name('Farm: "A/B" *1*') == "Farm- -A-B- -1-"
    assert paths.safe_name("..") == "unnamed"
    for bad in ("a/../b", "./x", "a//b", ""):
        with pytest.raises(ValueError):
            paths.checked(bad)
    assert paths.checked("Environmental Screenings/Farm S1") == "Environmental Screenings/Farm S1"
    fake = FakeConnectors()
    path, _ = fake.create_screening_folder("Farm/../x", "S1")
    assert all(seg not in ("..", ".") for seg in path.split("/"))


# 11. EXCO poll

def test_one_broken_thread_does_not_stop_the_poll():
    from coordinator.jobs import exco_poll

    fake = FakeConnectors(items={"1": {"fields": {}}, "2": {"fields": {}}})
    fake.slack_threads = {"t1": [{"ts": "t1"}, {"user": "U", "text": "ok"}], "t2": [{"ts": "t2"}]}
    fake.broken_threads = {"t1"}
    state = {"1": {"compliance": {"slack": {"ts": "t1"}}}, "2": {"compliance": {"slack": {"ts": "t2"}}}}
    graph = SimpleNamespace(get_state=lambda c: SimpleNamespace(values=state[c["configurable"]["thread_id"]]))
    out = exco_poll.run(graph, fake, lambda i: "xco_decision", lambda u, t, ts: None, lambda i, v: None, "lane")
    assert out["checked"] == 2 and out["failed"] == ["1"] and out["resumed"] == []


# 12. Delivery

def test_result_and_log_land_in_the_report_folder_and_the_requester_is_told(make, fields):
    graph, fake, _ = make(fields | {"requested_by": "104"})
    graph.invoke({"screening_id": "1", "events": []}, CFG)
    graph.invoke(Command(resume={"approved": True}), CFG)
    assert any(k.endswith("05 Report/Screening result.json") for k in fake.files)
    assert any(k.endswith("05 Report/Screening log.json") for k in fake.files)
    done = [c for c in fake.comments if "Screening draft ready" in c["body"]][-1]
    assert set(done["mentions"]) == {"103", "104"}


# Stale job

def test_stale_job_raises_a_screening_whose_due_date_is_close(app, fields):
    _appmod, client, wire = app
    soon = (datetime.now(UTC) + timedelta(days=1)).strftime("%Y-%m-%d")
    graph, fake = wire(fields | {"due_date": soon})
    graph.invoke({"screening_id": "1", "events": []}, CFG)
    r = client.post("/jobs/stale", headers={"Authorization": "Bearer t"}).json()
    assert r == {"raised": ["1"]}
    assert "needs attention" in fake.comments[-1]["body"] and "103" in fake.comments[-1]["mentions"]
