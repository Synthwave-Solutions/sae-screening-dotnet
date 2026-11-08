"""Intake check: are the required fields there, and is the spatial data usable? (US-3, US-4)"""
from coordinator.graph.deps import Deps


def intake_check(state: dict, deps: Deps) -> dict:
    fields = deps.connectors.get_item(state["screening_id"])["fields"] | state.get("fields", {})
    missing = [f for f in deps.settings.required_fields if not fields.get(f)]
    spatial = str(fields.get("spatial_data", "")).lower()
    if spatial and not spatial.endswith((".kml", ".kmz", ".shp", ".zip", ".geojson")):
        missing.append("spatial_data (a KML, KMZ or shapefile with the site polygon)")
    if fields.get("screening_type") not in (None, "", "rooftop", "ground_mount"):
        missing.append("screening_type (rooftop or ground_mount)")
    return {"fields": fields, "missing": missing, "events": [f"intake_check: {len(missing)} missing"]}
