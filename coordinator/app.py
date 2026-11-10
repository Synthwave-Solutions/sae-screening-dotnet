"""FastAPI app: the webhooks that start and resume screenings, and the scheduled jobs.

- /webhooks/monday: a new item starts a screening; a comment answers what the run is waiting on.
- /webhooks/slack: a reply (or a thumbs up) in the EXCO thread decides a compliance flag (CK-D08, CK-D10).
- /jobs/exco-poll: fallback for Slack events, every 10 minutes (session 3).
- /jobs/monitoring: re-checks clients flagged for monitoring (CK-D14).
- /webhooks/searchworks: a later alert from SearchWorks, if SearchWorks offers it. [confirm with SearchWorks]
"""
import json
import logging
from datetime import UTC, datetime

from fastapi import BackgroundTasks, FastAPI, Header, HTTPException, Request
from fastapi.responses import RedirectResponse
from langgraph.types import Command

from coordinator import commands
from coordinator.audit import make_sink
from coordinator.clients.connectors import FakeConnectors, HttpConnectors
from coordinator.config import get_settings
from coordinator.graph import lanes
from coordinator.graph.builder import build_graph
from coordinator.graph.deps import Deps
from coordinator.jobs import exco_poll, monitoring, searchworks_alert

log = logging.getLogger("coordinator")
settings = get_settings()
connectors = HttpConnectors(settings.connectors_url) if settings.connectors_mode == "http" else FakeConnectors()
graph = build_graph(Deps(connectors=connectors, settings=settings, audit=make_sink(settings.checkpoint_postgres_url)))
app = FastAPI(title="SAE Screening Coordinator")


def _config(item_id: str) -> dict:
    return {"configurable": {"thread_id": str(item_id)}}


def waiting_for(item_id: str) -> str | None:
    state = graph.get_state(_config(item_id))
    for task in state.tasks:
        for intr in task.interrupts:
            return intr.value.get("type")
    return None


def start(item_id: str, board_id: str) -> None:
    graph.invoke({"screening_id": str(item_id), "board_id": str(board_id), "events": []}, _config(item_id))


def resume(item_id: str, value: dict) -> None:
    graph.invoke(Command(resume=value), _config(item_id))


def _require_jobs_token(authorization: str | None) -> None:
    if not settings.jobs_token or authorization != f"Bearer {settings.jobs_token}":
        raise HTTPException(401, "jobs token required")


@app.get("/health")
def health() -> dict:
    return {"status": "ok", "env": settings.app_env, "model": settings.foundry_model}


@app.get("/oauth/monday/start")
def monday_oauth_start() -> RedirectResponse:
    """A person with access to the screening board opens this once (session 3: Gabby) and approves."""
    from connectors.monday_oauth import authorize_url

    url, _ = authorize_url(f"{settings.public_url}/oauth/monday/callback")
    return RedirectResponse(url)


@app.get("/oauth/monday/callback")
def monday_oauth_callback(code: str = "", error: str = "") -> dict:
    if error or not code:
        raise HTTPException(400, f"Monday authorisation failed: {error or 'no code'}")
    from connectors.monday_oauth import exchange_code

    token = exchange_code(code, f"{settings.public_url}/oauth/monday/callback")
    return {"authorised": True, "scope": token.get("scope", ""), "refreshable": bool(token.get("refresh_token"))}


@app.post("/webhooks/monday")
async def monday_webhook(request: Request, background: BackgroundTasks) -> dict:
    body = await request.json()
    if "challenge" in body:  # Monday verifies a new webhook URL by echoing the challenge
        return {"challenge": body["challenge"]}
    if settings.monday_signing_secret:
        from connectors.monday_oauth import verify_webhook

        if not verify_webhook(request.headers.get("authorization"), settings.monday_signing_secret):
            raise HTTPException(401, "bad Monday signature")

    event = body.get("event", {})
    item_id = str(event.get("pulseId") or event.get("itemId") or "")
    kind = event.get("type")
    if not item_id:
        return {"ignored": "no item"}

    if kind in ("create_pulse", "create_item"):
        background.add_task(start, item_id, str(event.get("boardId", "")))
        return {"started": item_id}

    if kind == "create_update":
        pending = waiting_for(item_id)
        value = commands.parse(pending, event.get("textBody") or event.get("body") or "") if pending else None
        if value is not None:
            if pending == "xco_decision":
                value |= {"by": str(event.get("userId", "")), "at": datetime.now(UTC).isoformat(timespec="minutes")}
            background.add_task(resume, item_id, value)
            return {"resumed": item_id, "waiting_for": pending}
        return {"ignored": "comment does not answer a pending question", "waiting_for": pending}

    return {"ignored": kind}


def exco_value(user: str, text: str, ts: str, permalink: str = "") -> dict | None:
    """A Slack message in the EXCO thread as a decision, if it is one and the author may decide."""
    if settings.exco_approvers and user not in settings.exco_approvers:
        return None
    decision = commands.parse_exco(text)
    if not decision:
        return None
    at = datetime.fromtimestamp(float(ts), UTC).isoformat(timespec="minutes") if ts else ""
    return {"decision": decision, "by": connectors.slack_user_name(user), "at": at, "grounds": text.strip(),
            "channel": "slack", "permalink": permalink}


@app.post("/webhooks/slack")
async def slack_webhook(request: Request, background: BackgroundTasks) -> dict:
    raw = await request.body()
    from connectors.slack import verify

    if not verify(settings.slack_signing_secret, request.headers.get("x-slack-request-timestamp", ""),
                  request.headers.get("x-slack-signature", ""), raw):
        raise HTTPException(401, "bad signature")
    body = json.loads(raw)
    if body.get("type") == "url_verification":
        return {"challenge": body["challenge"]}
    if request.headers.get("x-slack-retry-num"):
        return {"ignored": "retry"}  # first delivery already handled
    event = body.get("event", {})

    if event.get("type") == "message" and event.get("thread_ts") and not event.get("bot_id") \
            and not event.get("subtype") and event.get("channel") == settings.slack_exco_channel_id:
        thread, user, text, ts = event["thread_ts"], event.get("user", ""), event.get("text", ""), event.get("ts", "")
    elif event.get("type") == "reaction_added" and event.get("item", {}).get("channel") == settings.slack_exco_channel_id:
        reaction = {"+1": ":+1:", "thumbsup": ":+1:", "white_check_mark": ":white_check_mark:",
                    "-1": ":-1:", "thumbsdown": ":-1:"}.get(event.get("reaction", ""))
        if not reaction:
            return {"ignored": "reaction"}
        thread, user, text, ts = event["item"]["ts"], event.get("user", ""), reaction, event.get("event_ts", "")
    else:
        return {"ignored": event.get("type")}

    item_id = connectors.slack_screening_for_thread(thread)
    if not item_id or waiting_for(item_id) != "xco_decision":
        return {"ignored": "not a pending EXCO thread"}
    value = exco_value(user, text, ts)
    if value is None:
        return {"ignored": "not a decision, or not an approver"}
    background.add_task(resume, item_id, value)
    return {"resumed": item_id, "decision": value["decision"]}


@app.post("/jobs/exco-poll")
def exco_poll_job(authorization: str | None = Header(default=None)) -> dict:
    _require_jobs_token(authorization)
    return exco_poll.run(graph, connectors, waiting_for, exco_value, resume, lanes.FLAGGED)


@app.post("/jobs/monitoring")
def monitoring_job(authorization: str | None = Header(default=None)) -> dict:
    _require_jobs_token(authorization)
    return monitoring.run(connectors, settings)


@app.post("/webhooks/searchworks")
async def searchworks_webhook(request: Request, authorization: str | None = Header(default=None)) -> dict:
    _require_jobs_token(authorization)
    return searchworks_alert.handle(connectors, settings, await request.json())


@app.get("/screenings/{item_id}")
def screening_state(item_id: str) -> dict:
    state = graph.get_state(_config(item_id))
    return {"waiting_for": waiting_for(item_id), "next": list(state.next), "events": state.values.get("events", [])}
