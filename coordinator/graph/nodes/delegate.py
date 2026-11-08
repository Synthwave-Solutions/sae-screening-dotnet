"""Delegate to the specialists: Spatial through the PyQGIS runner, DFFE only for ground mount."""
from coordinator.graph import lanes
from coordinator.graph.deps import Deps
from specialists.spatial.runner import load_catalogue


def delegate(state: dict, deps: Deps) -> dict:
    deps.connectors.move_to_lane(state["screening_id"], lanes.SCREENING)
    try:
        spatial = deps.connectors.run_spatial_model(state["site_geojson"], state["fields"]["screening_type"])
    except NotImplementedError as exc:
        spatial = {"status": "stub", "note": str(exc)}
    results = {"spatial": spatial}

    if state["fields"].get("screening_type") == "ground_mount":
        dffe_dir = f"{state['folder_path']}/03 DFFE"
        pdfs = [n for n in deps.connectors.list_files(dffe_dir) if n.lower().endswith(".pdf")]
        pdf = deps.connectors.read_file(dffe_dir, pdfs[0]) if pdfs else None
        results["dffe_interpreter"] = deps.specialists["dffe_interpreter"](
            state | {"specialist_results": results}, pdf=pdf, catalogue=load_catalogue())
    return {"specialist_results": results, "events": [f"delegate: {', '.join(results)}"]}
