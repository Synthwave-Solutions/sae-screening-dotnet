import hashlib
import hmac
import json
import time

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
    assert commands.parse("xco_decision", "XCO: exception granted")["decision"] == "exception"
    assert commands.parse("xco_decision", "xco : not compliant")["decision"] == "not_compliant"
    assert commands.parse("xco_decision", "thanks all") is None


def test_any_sign_of_an_okay_is_enough_but_a_no_or_a_question_is_not():
    ok = ["Okay, go ahead", "I've read the document, please go ahead", "Happy to proceed on these grounds",
          "\U0001f44d", ":+1:", "Fine by me", "Approved"]
    no = ["Not compliant", "No, the issue stands", "Do not proceed", "Declined", "not okay"]
    for text in ok:
        assert commands.parse_exco(text) == "exception", text
    for text in no:
        assert commands.parse_exco(text) == "not_compliant", text
    assert commands.parse_exco("Is this the same company as last year?") is None
    assert commands.parse_exco("Thanks, looking into it") is None


def _signed(secret: str, body: bytes, ts: str | None = None) -> dict:
    ts = ts or str(int(time.time()))
    sig = "v0=" + hmac.new(secret.encode(), b"v0:" + ts.encode() + b":" + body, hashlib.sha256).hexdigest()
    return {"x-slack-request-timestamp": ts, "x-slack-signature": sig, "content-type": "application/json"}


def test_slack_signature():
    from connectors.slack import verify

    body = b'{"a":1}'
    h = _signed("s3cret", body)
    assert verify("s3cret", h["x-slack-request-timestamp"], h["x-slack-signature"], body)
    assert not verify("other", h["x-slack-request-timestamp"], h["x-slack-signature"], body)
    old = _signed("s3cret", body, ts=str(int(time.time()) - 3600))
    assert not verify("s3cret", old["x-slack-request-timestamp"], old["x-slack-signature"], body)


def test_slack_webhook_rejects_unsigned_and_answers_the_challenge(monkeypatch):
    monkeypatch.setenv("CONNECTORS_MODE", "fake")
    import coordinator.app as appmod

    monkeypatch.setattr(appmod.settings, "slack_signing_secret", "s3cret")
    client = TestClient(appmod.app)
    body = json.dumps({"type": "url_verification", "challenge": "xyz"}).encode()
    assert client.post("/webhooks/slack", content=body).status_code == 401
    r = client.post("/webhooks/slack", content=body, headers=_signed("s3cret", body))
    assert r.json() == {"challenge": "xyz"}


def test_only_listed_approvers_decide(monkeypatch):
    monkeypatch.setenv("CONNECTORS_MODE", "fake")
    import coordinator.app as appmod

    monkeypatch.setattr(appmod.settings, "exco_approver_slack_ids", "U_EXCO")
    assert appmod.exco_value("U_SOMEONE", "go ahead", "1700000000.0") is None
    v = appmod.exco_value("U_EXCO", "Go ahead, the supplier contract is with the subsidiary", "1700000000.0")
    assert v["decision"] == "exception" and v["by"] == "EXCO member" and "subsidiary" in v["grounds"]


def test_jobs_need_the_token(monkeypatch):
    monkeypatch.setenv("CONNECTORS_MODE", "fake")
    import coordinator.app as appmod

    monkeypatch.setattr(appmod.settings, "jobs_token", "t")
    client = TestClient(appmod.app)
    assert client.post("/jobs/monitoring").status_code == 401
    assert client.post("/jobs/monitoring", headers={"Authorization": "Bearer t"}).json() == {"checked": [], "flagged": []}


def test_board_plan_has_all_lanes():
    import yaml

    from scripts.setup_monday_board import ROOT, plan

    steps = plan(yaml.safe_load((ROOT / "config" / "board.yaml").read_text()))
    assert steps[0][0] == "create_board"
    assert "Finished (not compliant)" in steps[1][1]["defaults"]
    assert "Flagged (EXCO decision)" in steps[1][1]["defaults"]


def test_monday_webhook_jwt_is_verified():
    import base64

    from connectors.monday_oauth import verify_webhook

    def b64(d):
        return base64.urlsafe_b64encode(d).rstrip(b"=").decode()

    head, payload = b64(b'{"alg":"HS256","typ":"JWT"}'), b64(json.dumps({"exp": time.time() + 60}).encode())
    sig = b64(hmac.new(b"sign", f"{head}.{payload}".encode(), hashlib.sha256).digest())
    assert verify_webhook(f"{head}.{payload}.{sig}", "sign")
    assert not verify_webhook(f"{head}.{payload}.{sig}", "other")
    assert not verify_webhook(None, "sign")


def test_monday_token_store_and_fallback(tmp_path, monkeypatch):
    from connectors import monday_oauth

    monkeypatch.setenv("MONDAY_TOKEN_FILE", str(tmp_path / "t.json"))
    monkeypatch.delenv("MONDAY_TOKEN_STORE_URL", raising=False)
    monkeypatch.setenv("MONDAY_CLIENT_ID", "cid")
    import pytest

    with pytest.raises(RuntimeError, match="not authorised"):
        monday_oauth.access_token()
    monday_oauth._save({"access_token": "tok", "refresh_token": "r"})
    assert monday_oauth.access_token() == "tok"
    url, state = monday_oauth.authorize_url("https://x/cb")
    assert "client_id=cid" in url and state


def test_llm_provider_switch(monkeypatch):
    from coordinator import llm
    from coordinator.config import get_settings

    s = get_settings()
    monkeypatch.setattr(s, "llm_provider", "azure_openai")
    monkeypatch.setattr(s, "azure_openai_endpoint", "https://x.openai.azure.com")
    monkeypatch.setattr(s, "azure_openai_deployment", "gpt")
    assert llm.is_configured() and not llm.supports_research()
    assert llm.research("s", "u") == ("", [])
