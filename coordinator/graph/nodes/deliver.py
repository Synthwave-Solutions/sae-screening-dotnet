"""Deliver: outcome summary on the item (Monday fans out to email and Slack), card to Done (US-8)."""
from coordinator.graph import lanes
from coordinator.graph.deps import Deps


def deliver(state: dict, deps: Deps) -> dict:
    deps.connectors.comment(
        state["screening_id"],
        f"Screening complete. Report: {state['report_url']}. Outcome summary to follow from the Report Composer.",
        mention_user_ids=[state["env_rep"]],
    )
    deps.connectors.move_to_lane(state["screening_id"], lanes.DONE)
    return {"events": ["deliver: done"]}
