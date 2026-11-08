"""Fact-Checker: every finding carries a source before anything reaches the report (ADR-09)."""


def check(results: dict) -> dict:
    unsourced = []
    for f in results.get("compliance", {}).get("findings", []):
        if not f.get("source"):
            unsourced.append({"specialist": "compliance", "finding": f})
    for f in results.get("spatial", {}).get("findings", []):
        if f["result"] in ("site_hit", "buffer_hit", "no_hit") and not (f.get("source") and f.get("source_date")):
            unsourced.append({"specialist": "spatial", "finding": f["layer"], "missing": "source or source date"})
    dffe = results.get("dffe_interpreter", {})
    if dffe.get("status") == "done" and not dffe.get("source"):
        unsourced.append({"specialist": "dffe_interpreter", "missing": "source"})
    return {"status": "pass" if not unsourced else "fail", "unsourced": unsourced}


def run(state: dict) -> dict:
    return check(state.get("specialist_results", {}) | {"compliance": state.get("compliance", {})})
