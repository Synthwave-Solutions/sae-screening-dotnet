"""Production runner: QGIS reads and reprojects the layers, the shared reference logic judges them.

QGIS does the I/O (every format QGIS opens: shapefile, GeoPackage, KML, file geodatabase) and the
reprojection; `runner.run_model` does the evaluation. One evaluation path means the PyQGIS runner and
the reference runner cannot disagree, which is what the parallel run on the past screening checks.

Runs in the connectors image built from `Dockerfile.connectors` (QGIS installed). Untested until that
image runs against the real layer set. Map export per hit is the next step (see `export_maps`).
"""
from pathlib import Path

from shapely import wkb
from shapely.geometry import shape

from specialists.intake_triage.agent import to_metric
from specialists.spatial.runner import run_model

_APP = None


def _qgis():
    global _APP
    from qgis.core import QgsApplication

    if _APP is None:
        QgsApplication.setPrefixPath("/usr", True)
        _APP = QgsApplication([], False)
        _APP.initQgis()
    return _APP


def load_layers(catalogue: dict, layers_dir: Path, target_crs: str, bbox_metric=None) -> dict:
    """{layer id: [(shapely geometry in target_crs, attributes)]} for every catalogue layer with a file."""
    _qgis()
    from qgis.core import (
        QgsCoordinateReferenceSystem,
        QgsCoordinateTransform,
        QgsFeatureRequest,
        QgsProject,
        QgsRectangle,
        QgsVectorLayer,
    )

    target = QgsCoordinateReferenceSystem(target_crs)
    out: dict = {}
    for entry in catalogue["layers"]:
        if not entry.get("file"):
            continue
        path = layers_dir / entry["file"]
        if not path.exists():
            continue  # reported by run_model as layer_missing
        layer = QgsVectorLayer(str(path), entry["id"], "ogr")
        if not layer.isValid():
            continue
        to_target = QgsCoordinateTransform(layer.crs(), target, QgsProject.instance())
        request = QgsFeatureRequest()
        if bbox_metric is not None:  # only read features near the site: buffer extent plus margin
            back = QgsCoordinateTransform(target, layer.crs(), QgsProject.instance())
            request.setFilterRect(back.transformBoundingBox(QgsRectangle(*bbox_metric)))
        feats = []
        for f in layer.getFeatures(request):
            g = f.geometry()
            if g.isEmpty():
                continue
            g.transform(to_target)
            attrs = {fld.name(): f[fld.name()] for fld in layer.fields()}
            feats.append((wkb.loads(bytes(g.asWkb())), attrs))
        out[entry["id"]] = feats
    return out


def run_model_qgis(site_geojson: dict, screening_type: str, catalogue: dict, layers_dir: Path) -> list[dict]:
    site, crs = to_metric(shape(site_geojson))
    margin = max([e.get("buffer_m") or 0 for e in catalogue["layers"]] + [0]) + 1000
    minx, miny, maxx, maxy = site.bounds
    layers = load_layers(catalogue, layers_dir, crs.to_string(), (minx - margin, miny - margin, maxx + margin, maxy + margin))
    return run_model(site, screening_type, catalogue, layers)


def export_maps(*args, **kwargs):
    """One map per hit at site extent and at buffer extent, in the team's QGIS style (decision 06).
    Built once Gabby shares an example map and the .qml styles."""
    raise NotImplementedError("map export follows the example map from session 3")
