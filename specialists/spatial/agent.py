"""Spatial Analysis specialist entry point. Runs in the connectors service, next to the layers."""
from shapely.geometry import shape

from specialists.intake_triage.agent import to_metric
from specialists.spatial.runner import load_catalogue, run_model


def run_on_geojson(site_geojson: dict, screening_type: str, layers: dict | None,
                   catalogue: dict | None = None) -> dict:
    """Site in WGS84 GeoJSON; layers already in the same metric CRS as the returned site."""
    catalogue = catalogue or load_catalogue()
    configured = sum(1 for e in catalogue["layers"] if e.get("buffer_m") is not None)
    if layers is None:
        return {"status": "stub", "catalogue_version": catalogue["version"],
                "layers_configured": f"{configured}/{len(catalogue['layers'])}",
                "note": "waiting for the confirmed layer catalogue and the layers from SharePoint"}
    site, _ = to_metric(shape(site_geojson))
    findings = run_model(site, screening_type, catalogue, layers)
    return {"status": "done", "catalogue_version": catalogue["version"], "findings": findings,
            "source": "Spatial model over the SharePoint screening layers",
            "for_gabby": [f for f in findings if f["needs_human"]]}
