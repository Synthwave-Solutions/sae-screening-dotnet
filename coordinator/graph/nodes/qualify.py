"""Qualify by exception (R-008, R-009): company and KYC data are asked from the sales rep, the rest from the
engineering rep, and the env rep is informed when assigned. Repeats until complete. No hard stop."""
from langgraph.types import interrupt

from coordinator.graph import lanes
from coordinator.graph.deps import Deps
from specialists.intake_triage.agent import load_requirements


def request_info(state: dict, deps: Deps) -> dict:
    f = state["fields"]
    ask_sales = set(load_requirements().get("ask_sales", []))
    for_sales = [m for m in state["missing"] if m.split(" ")[0] in ask_sales]
    for_eng = [m for m in state["missing"] if m not in for_sales]
    who = []
    if for_sales and f.get("sales_rep"):
        who.append(f["sales_rep"])
    if for_eng and f.get("engineering_rep"):
        who.append(f["engineering_rep"])
    if f.get("env_rep"):
        who.append(f["env_rep"])
    lines = []
    if for_sales:
        lines.append(f"From sales: {'; '.join(for_sales)}.")
    if for_eng:
        lines.append(f"From engineering: {'; '.join(for_eng)}.")
    body = ("Before the screening can start, this request needs more information. " + " ".join(lines)
            + " Update the item, then reply with a comment that it is updated.")
    deps.connectors.comment(state["screening_id"], body, mention_user_ids=list(dict.fromkeys(who)))
    deps.connectors.move_to_lane(state["screening_id"], lanes.MISSING_INFO)
    return {"events": ["qualify: asked for missing information"]}


def await_info(state: dict, deps: Deps) -> dict:
    """Pauses until the item is updated. Resume value: {"fields": {...updated fields...}}."""
    update = interrupt({"type": "missing_info", "missing": state["missing"]})
    return {"fields": state["fields"] | update.get("fields", {}), "events": ["qualify: information received"]}
