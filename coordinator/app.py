"""FastAPI app: the webhooks that start and resume screenings, and the scheduled jobs.

- /webhooks/monday: a new item starts a screening; a comment answers what the run is waiting on.
- /webhooks/slack: a reply (or a thumbs up) in the EXCO thread decides a compliance flag (CK-D08, CK-D10).
- /jobs/exco-poll: fallback for Slack events, every 10 minutes (session 3).
- /jobs/monitoring: re-checks clients flagged for monitoring (CK-D14).
- /webhooks/searchworks: a later alert from SearchWorks, if SearchWorks offers it. [confirm with SearchWorks]
"""
import hmac
import json
import logging
import secrets as pysecrets
import threading
from datetime import UTC, datetime

from fastapi import BackgroundTasks, Cookie, FastAPI, Header, HTTPException, Request
from fastapi.responses import RedirectResponse
from langgraph.types import Command

from coordinator import commands
from coordinator.audit import make_sink
from coordinator.clients.connectors import FakeConnectors, HttpConnectors, signed
from coordinator.config import get_settings
from coordinator.graph import lanes
from coordinator.graph.builder import build_graph
from coordinator.graph.deps import Deps
from coordinator.jobs import exco_poll, monitoring, searchworks_alert

log = logging.getLogger("coordinator")
settings = get_settings()
connectors = signed(HttpConnectors(settings.connectors_url) if settings.connectors_mode == "http" else FakeConnectors())
graph = build_graph(Deps(connectors=connectors, settings=settings, audit=make_sink(settings.checkpoint_postgres_url)))
app = FastAPI(title="SAE Screening Coordinator")

# Per screening: one run at a time, the last error (R-152), the issue raised last by monitoring. Run one replica.
_locks: dict[str, threading.Lock] = {}
errors: dict[str, str] = {}
last_issue: dict[str, str] = {}


def _config(item_id: str) -> dict:
    return {"configurable": {"thread_id": str(item_id)}}


def _lock(item_id: str) -> threading.Lock:
    return _locks.setdefault(str(item_id), threading.Lock())


def pending(item_id: str) -> dict | None:
    """The interrupt payload the screening waits on, or None."""
    state = graph.get_state(_config(item_id))
    for task in state.tasks:
        for intr in task.interrupts:
            return intr.value
    return None


def waiting_for(item_id: str) -> str | None:
    return (pending(item_id) or {}).get("type")


def _short(exc: Exception) -> str:
    line = (str(exc).splitlines() or [""])[0].strip()
    return f"{type(exc).__name__}: {line}"[:200]


def _run(item_id: str, payload) -> None:
    """Invoke the graph; a failure is never silent (R-152): short error kept, comment on the item."""
    with _lock(item_id):
        try:
            graph.invoke(payload, _config(item_id))
            errors.pop(str(item_id), None)
        except Exception as exc:
            errors[str(item_id)] = _short(exc)
            log.exception("screening %s failed", item_id)
            try:
                connectors.comment(item_id, f"The screening stopped: {errors[str(item_id)]}. IT can retry it once the "
                                            "cause is fixed; nothing done so far is repeated.")
            except Exception as exc2:  # noqa: BLE001  Monday itself may be the cause; the error is kept
                log.warning("could not post the failure on %s: %s", item_id, exc2)


def start(item_id: str, board_id: str) -> None:
    if graph.get_state(_config(item_id)).values:  # already started: a retry, not a restart, continues it
        return
    _run(item_id, {"screening_id": str(item_id), "board_id": str(board_id), "events": []})


def resume(item_id: str, value: dict) -> None:
    _run(item_id, Command(resume=value))


def retry(item_id: str) -> dict:
    if str(item_id) not in errors:
        return {"ignored": "no failure to retry"}
    _run(item_id, None)  # continue from the last checkpoint: the failed step runs again
    return {"retried": item_id, "error": errors.get(str(item_id)), "waiting_for": waiting_for(item_id)}


def _same(a: str, b: str) -> bool:
    return hmac.compare_digest(a.encode(), b.encode())


def _require_jobs_token(authorization: str | None) -> None:
    if not settings.jobs_token or not _same(authorization or "", f"Bearer {settings.jobs_token}"):
        raise HTTPException(401, "jobs token required")


@app.get("/health")
def health() -> dict:
    return {"status": "ok", "env": settings.app_env, "model": settings.foundry_model}


@app.get("/oauth/monday/start")
def monday_oauth_start() -> RedirectResponse:
    """A person with access to the screening board opens this once (session 3: Gabby) and approves."""
    from connectors.monday_oauth import authorize_url

    url, state = authorize_url(f"{settings.public_url}/oauth/monday/callback", pysecrets.token_urlsafe(16))
    response = RedirectResponse(url)
    response.set_cookie("monday_oauth_state", state, max_age=600, httponly=True,
                        secure=settings.public_url.startswith("https"), samesite="lax")
    return response


@app.get("/oauth/monday/callback")
def monday_oauth_callback(code: str = "", error: str = "", state: str = "",
                          monday_oauth_state: str | None = Cookie(default=None)) -> dict:
    if not state or not monday_oauth_state or not _same(state, monday_oauth_state):
        raise HTTPException(400, "state does not match: start again at /oauth/monday/start")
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
    if settings.connectors_mode != "fake":  # fail closed: no signing secret, no webhook
        from connectors.monday_oauth import verify_webhook

        if not settings.monday_signing_secret or not verify_webhook(request.headers.get("authorization"),
                                                                    settings.monday_signing_secret):
            raise HTTPException(401, "bad Monday signature")
    return handle_monday_event(body.get("event", {}), background)


def handle_monday_event(event: dict, background) -> dict:
    item_id = str(event.get("pulseId") or event.get("itemId") or "")
    kind = event.get("type")
    if not item_id:
        return {"ignored": "no item"}

    if kind in ("create_pulse", "create_item"):
        background.add_task(start, item_id, str(event.get("boardId", "")))
        return {"started": item_id}

    if kind in ("change_column_value", "update_column_value") and event.get("columnId") == "env_rep":
        # R-016: assigning the environmental rep (daily huddle) starts the folder and the plan
        if waiting_for(item_id) != "assignment":
            return {"ignored": "not waiting for an assignment"}
        background.add_task(resume, item_id, {"by": str(event.get("userId", ""))})
        return {"resumed": item_id, "waiting_for": "assignment"}

    if kind == "create_update":
        text = event.get("textBody") or event.get("body") or ""
        if commands.is_agent(text):
            return {"ignored": "the agent's own comment"}
        wait = pending(item_id) or {}
        allowed = [str(a) for a in wait.get("allowed") or []]
        if allowed and str(event.get("userId", "")) not in allowed:
            return {"ignored": "this person may not answer this question", "waiting_for": wait.get("type")}
        kind_waiting = wait.get("type")
        value = commands.parse(kind_waiting, text) if kind_waiting else None
        if value is not None:
            if kind_waiting == "xco_decision":
                value |= {"by": str(event.get("userId", "")), "at": datetime.now(UTC).isoformat(timespec="minutes")}
            background.add_task(resume, item_id, value)
            return {"resumed": item_id, "waiting_for": kind_waiting}
        return {"ignored": "comment does not answer a pending question", "waiting_for": kind_waiting}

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


def _monitoring_status(item_id: str) -> tuple[bool, str | None]:
    state = graph.get_state(_config(item_id))
    active = bool(state.values) and bool(state.next)
    issue = last_issue.get(item_id)
    if issue is None and state.values:
        issue = (state.values.get("compliance") or {}).get("issue")
    return active, issue


@app.post("/jobs/monitoring")
def monitoring_job(authorization: str | None = Header(default=None)) -> dict:
    _require_jobs_token(authorization)
    return monitoring.run(connectors, settings, status=_monitoring_status,
                          remember=lambda i, issue: last_issue.__setitem__(i, issue))


@app.post("/jobs/stale")
def stale_job(authorization: str | None = Header(default=None)) -> dict:
    """R-010: a screening that has waited too long, or whose due date is close, is raised on the item."""
    _require_jobs_token(authorization)
    from coordinator.jobs import stale

    return stale.run(graph, connectors, settings)


@app.post("/jobs/retry/{item_id}")
def retry_job(item_id: str, authorization: str | None = Header(default=None)) -> dict:
    _require_jobs_token(authorization)
    return retry(item_id)


@app.post("/webhooks/searchworks")
async def searchworks_webhook(request: Request, authorization: str | None = Header(default=None)) -> dict:
    _require_jobs_token(authorization)
    return searchworks_alert.handle(connectors, settings, await request.json())


@app.get("/screenings/{item_id}")
def screening_state(item_id: str, authorization: str | None = Header(default=None)) -> dict:
    _require_jobs_token(authorization)
    state = graph.get_state(_config(item_id))
    if not state.values:
        raise HTTPException(404, "unknown screening")
    return {"waiting_for": waiting_for(item_id), "next": list(state.next), "error": errors.get(str(item_id)),
            "events": state.values.get("events", [])}
