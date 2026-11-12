"""Delegate to the specialists: Spatial always, DFFE only for ground mount.

R-078: nothing here stops the screening. An error in either becomes a finding for the environmental rep, and the
screening continues to the fact-check and the report.
"""
from coordinator.graph import lanes
from coordinator.graph.deps import Deps
from specialists.spatial.runner import load_catalogue


def delegate(state: dict, deps: Deps) -> dict:
    deps.connectors.move_to_lane(state["screening_id"], lanes.SCREENING)
    try:
        spatial = deps.connectors.run_spatial_model(state["site_geojson"], state["fields"]["screening_type"])
    except NotImplementedError as exc:
        spatial = {"status": "stub", "note": str(exc)}
    except Exception as exc:  # noqa: BLE001  a spatial error is a finding, never a stop
        spatial = {"status": "error", "note": str(exc).splitlines()[0] if str(exc) else type(exc).__name__,
                   "findings": [{"layer": "Spatial model", "result": "error", "needs_human": True, "buffer_m": None,
                                 "distance_m": None, "source": None, "source_date": None,
                                 "reason": f"the spatial model could not run ({type(exc).__name__}): "
                                           "a person must screen the layers"}]}
    results = {"spatial": spatial}
    from specialists.spatial import document as spatial_doc

    results["spatial"]["doc_url"] = deps.connectors.upload_file(
        f"{state['folder_path']}/{spatial_doc.FOLDER}", spatial_doc.FILENAME, spatial_doc.build(spatial, state["fields"]))

    if state["fields"].get("screening_type") == "ground_mount":
        try:
            dffe_dir = f"{state['folder_path']}/03 DFFE"
            pdfs = [n for n in deps.connectors.list_files(dffe_dir) if n.lower().endswith(".pdf")]
            pdf = deps.connectors.read_file(dffe_dir, pdfs[0]) if pdfs else None
            results["dffe_interpreter"] = deps.specialists["dffe_interpreter"](
                state | {"specialist_results": results}, pdf=pdf, catalogue=load_catalogue())
        except Exception as exc:  # noqa: BLE001  an unreadable DFFE report is a finding, never a stop
            results["dffe_interpreter"] = {"status": "error", "ratings": {}, "differences": [],
                                           "specialist_assessments": [],
                                           "note": f"the DFFE report could not be read ({type(exc).__name__})"}
    return {"specialist_results": results, "events": [f"delegate: {', '.join(results)}"]}
