"""Spatial Analysis specialist entry point, called by the Coordinator's delegate node."""
from specialists.spatial.runner import load_catalogue


def run(state: dict, site=None, layers=None) -> dict:
    catalogue = load_catalogue()
    if site is None or layers is None:
        configured = sum(1 for e in catalogue["layers"] if e.get("buffer_m") is not None)
        return {"status": "stub", "catalogue_version": catalogue["version"],
                "layers_configured": f"{configured}/{len(catalogue['layers'])}",
                "note": "waiting for the confirmed layer catalogue and the layers from SharePoint"}
    from specialists.spatial.runner import run_model

    findings = run_model(site, state["fields"]["screening_type"], catalogue, layers)
    return {"status": "done", "catalogue_version": catalogue["version"], "findings": findings,
            "for_gabby": [f for f in findings if f["needs_human"]]}
