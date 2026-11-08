"""Deliver: outcome summary on the item (Monday fans out to email and Slack), card to Done (US-8)."""
from coordinator.graph import lanes
from coordinator.graph.deps import Deps


def deliver(state: dict, deps: Deps) -> dict:
    summary = state["specialist_results"]["report"]["summary"]
    points = "".join(f"\n- {r}" for r in state.get("outcome_reasons", []))
    deps.connectors.comment(
        state["screening_id"],
        f"Screening draft ready: {state['report_url']}\n{summary}{points}\nThe decision is yours.",
        mention_user_ids=[state["env_rep"]],
    )
    deps.connectors.move_to_lane(state["screening_id"], lanes.DONE)
    return {"events": ["deliver: done"]}
