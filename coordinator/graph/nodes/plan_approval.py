"""HITL gate 1: the rep approves the plan before anything runs (ADR-01).

Split in two nodes on purpose: on resume LangGraph re-runs the interrupted node from the top, so the
Monday note is posted in `request_approval` and only the wait sits in `plan_approval`.
"""
from langgraph.types import interrupt

from coordinator.graph.deps import Deps


def request_approval(state: dict, deps: Deps) -> dict:
    deps.connectors.comment(
        state["screening_id"],
        f"The screening plan is ready for your review: {state['plan_doc_url']}\n"
        "Edit it in place if needed, then reply 'approved' to start, or tell me what to change.",
        mention_user_ids=[state["env_rep"]],
    )
    return {"events": ["plan_approval: note posted"]}


def plan_approval(state: dict, deps: Deps) -> dict:
    """Resume value: {"approved": bool, "feedback": str}."""
    # only the environmental rep may answer (ADR-66)
    decision = interrupt({"type": "plan_approval", "plan_doc_url": state["plan_doc_url"],
                          "allowed": [r for r in (state.get("env_rep"),) if r]})
    return {"plan_approved": bool(decision.get("approved")), "plan_feedback": decision.get("feedback", ""),
            "events": [f"plan_approval: {'approved' if decision.get('approved') else 'changes requested'}"]}
