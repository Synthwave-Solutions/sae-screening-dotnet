"""Fact-check (R-095, R-097: unsupported findings go to the env rep as questions), then the report with the
consolidation section and a proposed outcome, plus a machine-readable result next to it (R-107)."""
import json

from coordinator.graph import lanes
from coordinator.graph.deps import Deps


def compose(state: dict, deps: Deps) -> dict:
    deps.connectors.move_to_lane(state["screening_id"], lanes.REPORT)
    results = dict(state["specialist_results"])
    results["factcheck"] = deps.specialists["factcheck"](state | {"specialist_results": results})
    if results["factcheck"].get("status") == "fail":
        deps.connectors.comment(
            state["screening_id"],
            "The fact-check found findings without a source; please check them before the report is used: "
            + "; ".join(str(x) for x in results["factcheck"].get("unsupported", [])),
            mention_user_ids=[r for r in (state.get("env_rep"),) if r])
    report = deps.specialists["report"](state | {"specialist_results": results})
    folder = f"{state['folder_path']}/05 Report"
    url = deps.connectors.upload_file(folder, "Screening report (draft).docx", report.pop("docx"))
    results["report"] = report
    f = state["fields"]
    result = {
        "screening": state["screening_id"],
        "site": {"id": f.get("site_id"), "name": f.get("site_name"), "type": f.get("screening_type"),
                 "area_ha": state.get("site_area_ha")},
        "outcome": report["outcome"], "reasons": report["reasons"],
        "compliance": {k: state.get("compliance", {}).get(k) for k in ("status", "issue", "doc_url")} | {
            "exco": state.get("xco_detail")},
        "spatial": results.get("spatial"), "dffe": results.get("dffe_interpreter"),
        "fact_check": results["factcheck"], "report": url,
    }
    deps.connectors.upload_file(folder, "Screening result.json", json.dumps(result, indent=2, default=str).encode())
    return {"report_url": url, "specialist_results": results, "outcome": report["outcome"],
            "outcome_reasons": report["reasons"], "events": [f"compose: report drafted, proposed {report['outcome']}"]}
