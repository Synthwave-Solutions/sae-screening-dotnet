from fastapi.testclient import TestClient

from coordinator import commands


def test_monday_challenge_is_echoed(monkeypatch):
    monkeypatch.setenv("CONNECTORS_MODE", "fake")
    from coordinator.app import app

    r = TestClient(app).post("/webhooks/monday", json={"challenge": "abc"})
    assert r.json() == {"challenge": "abc"}


def test_commands():
    assert commands.parse("plan_approval", "Approved, go ahead") == {"approved": True}
    assert commands.parse("plan_approval", "Please add servitudes")["approved"] is False
    assert commands.parse("xco_decision", "XCO: exception granted") == {"decision": "exception"}
    assert commands.parse("xco_decision", "xco : not compliant") == {"decision": "not_compliant"}
    assert commands.parse("xco_decision", "thanks all") is None


def test_board_plan_has_all_lanes():
    import yaml

    from scripts.setup_monday_board import ROOT, plan

    steps = plan(yaml.safe_load((ROOT / "config" / "board.yaml").read_text()))
    assert steps[0][0] == "create_board"
    assert "Finished (not compliant)" in steps[1][1]["defaults"]
