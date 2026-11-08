"""Assignment: the env rep is assigned in the daily huddle; the agent reads it (agreed in session 2)."""
from coordinator.graph.deps import Deps


def assign(state: dict, deps: Deps) -> dict:
    rep = state["fields"].get("env_rep") or state.get("env_rep")
    if not rep:
        raise ValueError("no environmental rep assigned: the run should only start once a rep is assigned")
    return {"env_rep": rep, "events": [f"assign: env rep {rep}"]}
