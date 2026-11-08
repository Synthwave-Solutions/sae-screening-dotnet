"""HITL gate 2: compliance first, hard stop on a flag, XCO decides through Rethabile (ADR-03 to ADR-06)."""
import json

from langgraph.types import interrupt

from coordinator.graph import lanes
from coordinator.graph.deps import Deps
from specialists.compliance import agent as compliance


def compliance_first(state: dict, deps: Deps) -> dict:
    deps.connectors.move_to_lane(state["screening_id"], lanes.COMPLIANCE)
    result = compliance.run(compliance.entities_from_fields(state["fields"]), deps.kyc)
    deps.connectors.upload_file(state["folder_path"], "Compliance findings.json",
                                json.dumps(result, indent=2).encode())
    if result["status"] == "flag":
        deps.connectors.move_to_lane(state["screening_id"], lanes.ESCALATED)
        flags = [f for f in result["findings"] if f["severity"] == "flag"]
        deps.connectors.comment(
            state["screening_id"],
            f"Compliance hard stop: {len(flags)} finding(s) need an XCO decision. Details and sources are in "
            f"the screening folder. Reply 'XCO: exception' to continue or 'XCO: not compliant' to close.",
            mention_user_ids=[u for u in (deps.settings.xco_escalation_user_id,) if u],
        )
    return {"compliance": result, "events": [f"compliance_first: {result['status']}"]}


def xco_decision(state: dict, deps: Deps) -> dict:
    """Resume value: {"decision": "exception" | "not_compliant"}."""
    decision = interrupt({"type": "xco_decision", "findings": state["compliance"]["findings"]})
    value = decision.get("decision")
    if value not in ("exception", "not_compliant"):
        raise ValueError(f"unknown XCO decision: {value!r}")
    return {"xco_decision": value, "events": [f"xco_decision: {value}"]}


def close_not_compliant(state: dict, deps: Deps) -> dict:
    deps.connectors.move_to_lane(state["screening_id"], lanes.FINISHED_NOT_COMPLIANT)
    deps.connectors.comment(state["screening_id"], "Closed: not compliant, by XCO decision.")
    return {"outcome": "not_compliant", "events": ["closed: not compliant"]}
