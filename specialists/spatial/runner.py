"""Reference runner for the standard spatial model, in pure Python (shapely).

It defines the contract and the finding format Gabby asked for ("it read this layer, it applied this buffer").
Production runs the same catalogue through PyQGIS (see qgis_runner.py) on the layers in SharePoint;
both must return identical findings, which the parallel run on the past screening checks.
"""
from dataclasses import asdict, dataclass, field
from pathlib import Path

import yaml
from shapely.geometry.base import BaseGeometry

CATALOGUE_PATH = Path(__file__).with_name("layer_catalogue.yaml")


class SiteGeometryError(ValueError):
    """The site must be a polygon; a point cannot be screened."""


@dataclass
class Finding:
    layer: str
    source: str | None
    source_date: str | None
    buffer_m: float | None
    result: str  # site_hit | buffer_hit | no_hit | not_applicable | not_configured | layer_missing
    distance_m: float | None = None
    attributes: list[dict] = field(default_factory=list)
    meaning: str | None = None
    legislation: str | None = None
    needs_human: bool = False
    reason: str = ""
    risk: str | None = None  # high | medium | low | negligible, from the attribute rules (session 3)
    checklist_item: str | None = None
    triggers: list[str] = field(default_factory=list)  # Appendix B ids a hit sets off
    on_site_check: bool = False  # a high-risk item: the focus of an on-site investigation, never a stop

RISK_ORDER = ["negligible", "low", "medium", "high"]


def site_province(site: BaseGeometry, catalogue: dict, layers: dict) -> str | None:
    """The province the site is in, from the province boundaries layer (largest overlap wins)."""
    pid = catalogue.get("province_layer")
    feats = layers.get(pid) if pid else None
    if not feats:
        return None
    best = max(feats, key=lambda fa: fa[0].intersection(site).area, default=None)
    if best is None or best[0].intersection(site).area == 0:
        return None
    attrs = best[1]
    return attrs.get("province") or attrs.get("PROVINCE") or attrs.get("name") or attrs.get("NAME")


def _risk(entry: dict, hits: list[tuple[BaseGeometry, dict]]) -> str | None:
    rules, attr = entry.get("attribute_rules") or {}, entry.get("attribute")
    if not rules or not attr:
        return None
    levels = [rules.get(str(a.get(attr))) for _, a in hits]
    levels = [lv for lv in levels if lv in RISK_ORDER]
    return max(levels, key=RISK_ORDER.index) if levels else None


def load_catalogue(path: Path = CATALOGUE_PATH) -> dict:
    return yaml.safe_load(path.read_text())


def run_model(site: BaseGeometry, screening_type: str, catalogue: dict,
              layers: dict[str, list[tuple[BaseGeometry, dict]]]) -> list[dict]:
    """Run every catalogue layer against the site. Geometries must share one metric CRS."""
    rooftop_point = screening_type == "rooftop" and site.geom_type in ("Point", "MultiPoint")  # session 2
    if site.geom_type not in ("Polygon", "MultiPolygon") and not rooftop_point:
        raise SiteGeometryError(f"site is a {site.geom_type}; a polygon is required")

    findings: list[Finding] = []
    province = site_province(site, catalogue, layers)
    for entry in catalogue["layers"]:
        if entry["id"] == catalogue.get("province_layer"):
            continue  # used to pick the province files, not a screening layer
        base = {"layer": entry["name"], "source": entry.get("source"), "source_date": entry.get("source_date"),
                "buffer_m": entry.get("buffer_m"), "meaning": entry.get("meaning"), "legislation": entry.get("legislation"),
                "checklist_item": entry.get("checklist_item")}
        if entry.get("scope") == "province" and province and entry.get("province") \
                and entry["province"].lower() != str(province).lower():
            findings.append(Finding(**base, result="not_applicable", reason=f"other province (site in {province})"))
            continue
        if screening_type == "rooftop" and entry.get("rooftop") == "not_applicable":
            findings.append(Finding(**base, result="not_applicable", reason="rooftop, by catalogue rule"))
            continue
        if entry.get("buffer_m") is None or entry.get("hit_rule") is None:
            findings.append(Finding(**base, result="not_configured", needs_human=True,
                                    reason="catalogue entry incomplete: buffer or rule not set"))
            continue
        features = layers.get(entry["id"])
        if features is None:
            findings.append(Finding(**base, result="layer_missing", needs_human=True, reason="layer file not found"))
            continue

        buffered = site.buffer(float(entry["buffer_m"]))
        attr = entry.get("attribute")
        site_hits = [(g, a) for g, a in features if g.intersects(site)]
        buffer_hits = [(g, a) for g, a in features if g.intersects(buffered)]
        hits = site_hits or buffer_hits
        if not hits:
            findings.append(Finding(**base, result="no_hit"))
            continue
        risk = _risk(entry, hits)
        high = risk == "high"
        findings.append(Finding(
            **base,
            result="site_hit" if site_hits else "buffer_hit",
            distance_m=round(min(g.distance(site) for g, _ in hits), 1),
            attributes=[{attr: a.get(attr)} if attr else a for _, a in hits],
            needs_human=entry["hit_rule"] == "flag" or high,
            reason=f"rule: {entry['hit_rule']}" + (f", risk {risk} by attribute" if risk else ""),
            risk=risk,
            triggers=list(entry.get("triggers") or []),
            on_site_check=high,
        ))
    return [asdict(f) for f in findings]
