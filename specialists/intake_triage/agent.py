"""Intake & Triage: is the request complete and correct for its type, and is the site a usable polygon?

Mostly upfront and deterministic. Wrong input goes back to the sales or engineering rep (no hard stop).
"""
import io
import json
import zipfile
from pathlib import Path
from xml.etree import ElementTree as ET

import numpy as np
import shapely
import yaml
from pyproj import CRS, Transformer
from pyproj.aoi import AreaOfInterest
from pyproj.database import query_utm_crs_info
from shapely.geometry import MultiPoint, MultiPolygon, Point, Polygon, mapping, shape
from shapely.geometry.base import BaseGeometry
from shapely.ops import unary_union

REQ_PATH = Path(__file__).with_name("requirements.yaml")
KML_NS = {"k": "http://www.opengis.net/kml/2.2"}


def load_requirements(path: Path = REQ_PATH) -> dict:
    return yaml.safe_load(path.read_text())


def _coords(text: str) -> list[tuple[float, float]]:
    out = []
    for token in text.split():
        parts = token.split(",")
        out.append((float(parts[0]), float(parts[1])))
    return out


def parse_kml(data: bytes, filename: str = "site.kml") -> BaseGeometry:
    """KML or KMZ to a WGS84 geometry (lon, lat). Polygons are unioned; points returned as points."""
    if filename.lower().endswith(".kmz") or data[:2] == b"PK":
        with zipfile.ZipFile(io.BytesIO(data)) as z:
            name = next(n for n in z.namelist() if n.lower().endswith(".kml"))
            data = z.read(name)
    root = ET.fromstring(data)
    polys = []
    for poly in root.iter("{http://www.opengis.net/kml/2.2}Polygon"):
        outer = poly.find(".//k:outerBoundaryIs//k:coordinates", KML_NS)
        inners = [_coords(i.text) for i in poly.findall(".//k:innerBoundaryIs//k:coordinates", KML_NS)]
        polys.append(Polygon(_coords(outer.text), inners))
    if polys:
        return unary_union(polys)
    pt = root.find(".//k:Point/k:coordinates", KML_NS)
    if pt is not None:
        return Point(_coords(pt.text)[0])
    raise ValueError("no Polygon or Point found in the KML")


def parse_geojson(data: bytes) -> BaseGeometry:
    doc = json.loads(data)
    feats = doc["features"] if doc.get("type") == "FeatureCollection" else [doc]
    return unary_union([shape(f.get("geometry", f)) for f in feats])


def parse_site(data: bytes, filename: str) -> BaseGeometry:
    name = filename.lower()
    if name.endswith((".kml", ".kmz")):
        return parse_kml(data, filename)
    if name.endswith((".geojson", ".json")):
        return parse_geojson(data)
    raise ValueError(f"unsupported spatial file {filename}: send KML, KMZ or GeoJSON (shapefile via QGIS)")


def utm_crs(geom_wgs84: BaseGeometry) -> CRS:
    """The UTM zone that contains the site: metres, so buffers and areas are honest."""
    c = geom_wgs84.centroid
    info = query_utm_crs_info(datum_name="WGS 84", area_of_interest=AreaOfInterest(c.x, c.y, c.x, c.y))[0]
    return CRS.from_epsg(info.code)


def to_metric(geom_wgs84: BaseGeometry, crs: CRS | None = None) -> tuple[BaseGeometry, CRS]:
    crs = crs or utm_crs(geom_wgs84)
    t = Transformer.from_crs("EPSG:4326", crs, always_xy=True)
    moved = shapely.transform(geom_wgs84, lambda c: np.column_stack(t.transform(c[:, 0], c[:, 1])))
    return moved, crs


def check(fields: dict, site_file: tuple[str, bytes] | None, req: dict | None = None) -> dict:
    """Returns {"missing": [...], "site_geojson": {...} | None, "area_ha": float | None, "crs": str | None}."""
    req = req or load_requirements()
    stype = fields.get("screening_type")
    needed = req["common"] + req.get(stype, []) if stype in ("rooftop", "ground_mount") else req["common"]
    missing = [f for f in needed if not fields.get(f)]
    if fields.get("screening_type") and stype not in ("rooftop", "ground_mount"):
        missing.append("screening_type (rooftop or ground_mount)")

    out = {"missing": missing, "site_geojson": None, "area_ha": None, "crs": None}
    if site_file is None:
        if "spatial_data" not in missing:
            missing.append("spatial_data (the file could not be read)")
        return out
    try:
        geom = parse_site(site_file[1], site_file[0])
    except Exception as exc:  # noqa: BLE001  any unreadable file is missing information for the rep, never a crash
        missing.append(f"spatial_data (the file could not be read: {str(exc).splitlines()[0] if str(exc) else type(exc).__name__})")
        return out
    g = req["geometry"]
    if stype == "rooftop" and g.get("rooftop_accepts_point", True) and isinstance(geom, (Point, MultiPoint)):
        # session 2: a point is fine for a rooftop
        out.update(site_geojson=mapping(geom), crs=utm_crs(geom).to_string())
        return out
    if isinstance(geom, (Polygon, MultiPolygon)) and not geom.is_valid:
        from shapely.validation import explain_validity

        missing.append(f"spatial_data (the site polygon is not valid: {explain_validity(geom)})")
        return out
    if not isinstance(geom, (Polygon, MultiPolygon)):
        if g["require_polygon"]:
            missing.append("spatial_data (a polygon of the site, not a point)")
        return out
    metric, crs = to_metric(geom)
    area_ha = metric.area / 10_000
    if area_ha > g["max_area_ha"] or metric.area < g["min_area_m2"]:
        missing.append(f"spatial_data (site area {area_ha:.1f} ha looks wrong, please check the file)")
    out.update(site_geojson=mapping(geom), area_ha=round(area_ha, 2), crs=crs.to_string())
    return out


def run(state: dict) -> dict:
    return {"status": "done", "missing": state.get("missing", [])}
