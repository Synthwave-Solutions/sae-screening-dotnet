"""Qualify by exception: tell the sales or engineering rep what is missing, cc the env rep, then wait. No hard stop."""
from langgraph.types import interrupt

from coordinator.graph import lanes
from coordinator.graph.deps import Deps


def request_info(state: dict, deps: Deps) -> dict:
    f = state["fields"]
    who = [u for u in (f.get("sales_rep"), f.get("engineering_rep"), state.get("env_rep")) if u]
    body = "Before we can screen this site we need:\n- " + "\n- ".join(state["missing"])
    deps.connectors.comment(state["screening_id"], body, mention_user_ids=who)
    deps.connectors.move_to_lane(state["screening_id"], lanes.MISSING_INFO)
    return {"events": ["qualify: asked for missing information"]}


def await_info(state: dict, deps: Deps) -> dict:
    """Pauses until the item is updated. Resume value: {"fields": {...updated fields...}}."""
    update = interrupt({"type": "missing_info", "missing": state["missing"]})
    return {"fields": state["fields"] | update.get("fields", {}), "events": ["qualify: information received"]}
