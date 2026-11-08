"""Fact-check and compose: every finding sourced, then the report with the consolidation section."""
from coordinator.graph import lanes
from coordinator.graph.deps import Deps


def compose(state: dict, deps: Deps) -> dict:
    deps.connectors.move_to_lane(state["screening_id"], lanes.REPORT)
    check = deps.specialists["factcheck"](state)
    report = deps.specialists["report"](state | {"factcheck": check})
    url = report.get("url") or f"{state['folder_url']}/Screening report (draft).docx"
    return {"report_url": url, "specialist_results": state["specialist_results"] | {"factcheck": check, "report": report},
            "events": ["compose: report drafted"]}
