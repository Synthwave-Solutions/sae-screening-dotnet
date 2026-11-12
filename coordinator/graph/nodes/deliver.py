"""Deliver (R-111, R-112, R-132): the outcome summary to the env rep and the requester (high risks, what to
include in costing), the card to Done, and the screening log next to the report. The rep decides."""
import json
from datetime import UTC, datetime

from coordinator.graph import lanes
from coordinator.graph.deps import Deps


def deliver(state: dict, deps: Deps) -> dict:
    results = state["specialist_results"]
    lines = [f"Screening draft ready: {state['report_url']}", results["report"]["summary"]]
    lines += [f"- {r}" for r in state.get("outcome_reasons", [])]
    on_site = [x["layer"] for x in results.get("spatial", {}).get("findings", []) if x.get("on_site_check")]
    if on_site:
        lines.append(f"High risks to verify on site: {', '.join(on_site)}.")
    costing = list(dict.fromkeys(
        list(results.get("dffe_interpreter", {}).get("specialist_assessments", []))
        + [t for x in results.get("spatial", {}).get("findings", []) for t in x.get("triggers", [])]))
    if costing:
        lines.append(f"For costing: {'; '.join(costing)}.")
    lines.append("The decision is yours.")
    who = list(dict.fromkeys(x for x in (state.get("env_rep"), state["fields"].get("requested_by")) if x))
    deps.connectors.comment(state["screening_id"], "\n".join(x for x in lines if x), mention_user_ids=who)
    deps.connectors.move_to_lane(state["screening_id"], lanes.DONE)
    events = list(state.get("events", [])) + [f"{datetime.now(UTC):%Y-%m-%dT%H:%M:%SZ} deliver: done"]
    deps.connectors.upload_file(f"{state['folder_path']}/05 Report", "Screening log.json",
                                json.dumps({"screening": state["screening_id"], "events": events}, indent=2).encode())
    return {"events": ["deliver: done"]}
