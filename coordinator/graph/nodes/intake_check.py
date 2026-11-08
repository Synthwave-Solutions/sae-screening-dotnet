"""Intake check: complete and correct for its type, and a usable site polygon? (US-3, US-4)"""
from coordinator.graph.deps import Deps
from specialists.intake_triage import agent as triage


def intake_check(state: dict, deps: Deps) -> dict:
    fields = deps.connectors.get_item(state["screening_id"])["fields"] | state.get("fields", {})
    site_file = deps.connectors.get_item_file(state["screening_id"], "spatial_data")
    out = triage.check(fields, site_file)
    return {
        "fields": fields,
        "missing": out["missing"],
        "site_geojson": out["site_geojson"],
        "site_area_ha": out["area_ha"],
        "site_crs": out["crs"],
        "events": [f"intake_check: {len(out['missing'])} missing"
                   + (f", site {out['area_ha']} ha" if out["area_ha"] else "")],
    }
