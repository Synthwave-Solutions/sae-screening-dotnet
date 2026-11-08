"""Fact-check, then compose the report with the consolidation section and a proposed outcome."""
from coordinator.graph import lanes
from coordinator.graph.deps import Deps


def compose(state: dict, deps: Deps) -> dict:
    deps.connectors.move_to_lane(state["screening_id"], lanes.REPORT)
    results = dict(state["specialist_results"])
    results["factcheck"] = deps.specialists["factcheck"](state | {"specialist_results": results})
    report = deps.specialists["report"](state | {"specialist_results": results})
    url = deps.connectors.upload_file(f"{state['folder_path']}/05 Report", "Screening report (draft).docx",
                                      report.pop("docx"))
    results["report"] = report
    return {"report_url": url, "specialist_results": results, "outcome": report["outcome"],
            "outcome_reasons": report["reasons"], "events": [f"compose: report drafted, proposed {report['outcome']}"]}
