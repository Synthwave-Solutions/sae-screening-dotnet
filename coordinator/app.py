"""FastAPI app: the Monday webhook endpoint that starts and resumes screenings."""
import logging

from fastapi import BackgroundTasks, FastAPI, Request
from langgraph.types import Command

from coordinator import commands
from coordinator.clients.connectors import FakeConnectors, HttpConnectors
from coordinator.config import get_settings
from coordinator.graph.builder import build_graph
from coordinator.graph.deps import Deps

log = logging.getLogger("coordinator")
settings = get_settings()
connectors = HttpConnectors(settings.connectors_url) if settings.connectors_mode == "http" else FakeConnectors()
from coordinator.audit import make_sink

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


@app.get("/health")
def health() -> dict:
    return {"status": "ok", "env": settings.app_env, "model": settings.foundry_model}


@app.post("/webhooks/monday")
async def monday_webhook(request: Request, background: BackgroundTasks) -> dict:
    body = await request.json()
    if "challenge" in body:  # Monday verifies a new webhook URL by echoing the challenge
        return {"challenge": body["challenge"]}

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
            background.add_task(resume, item_id, value)
            return {"resumed": item_id, "waiting_for": pending}
        return {"ignored": "comment does not answer a pending question", "waiting_for": pending}

    return {"ignored": kind}


@app.get("/screenings/{item_id}")
def screening_state(item_id: str) -> dict:
    state = graph.get_state(_config(item_id))
    return {"waiting_for": waiting_for(item_id), "next": list(state.next), "events": state.values.get("events", [])}
