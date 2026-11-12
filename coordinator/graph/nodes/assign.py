"""Assignment (R-015, R-016, ADR-65): the environmental rep is assigned by a person in the daily huddle, never by
the agent. Until the rep is on the item the screening waits; the assignment starts the folder and the plan."""
from langgraph.types import interrupt

from coordinator.graph import lanes
from coordinator.graph.deps import Deps


def assign(state: dict, deps: Deps) -> dict:
    fields = deps.connectors.get_item(state["screening_id"])["fields"] | {
        k: v for k, v in state.get("fields", {}).items() if k != "env_rep"}
    rep = fields.get("env_rep")
    return {"fields": fields, "env_rep": rep or None,
            "events": [f"assign: {rep or 'waiting for the daily huddle'}"]}


def request_assignment(state: dict, deps: Deps) -> dict:
    deps.connectors.move_to_lane(state["screening_id"], lanes.NEW)
    deps.connectors.comment(state["screening_id"],
                            "The request is complete. It starts as soon as an environmental rep is assigned on the item.")
    return {"events": ["assign: waiting for the environmental rep"]}


def await_assignment(state: dict, deps: Deps) -> dict:
    """Resumed by a column change of env_rep on the item."""
    interrupt({"type": "assignment"})
    return {"events": ["assign: rep assigned"]}
