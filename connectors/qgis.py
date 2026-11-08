"""PyQGIS runner endpoint. Runs the standard spatial model over the layers in SharePoint (ADR-10).
See specialists/spatial/qgis_runner.py for the planned processing chain."""
from specialists.spatial.qgis_runner import run_model_qgis

__all__ = ["run_model_qgis"]
