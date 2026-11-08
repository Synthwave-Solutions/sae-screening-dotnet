"""DFFE Interpreter (ground mount only): read the DFFE screening report PDF the team drops in the folder,
extract the sensitivity per theme and the specialist assessments it asks for, and note where our own
GIS buffers flag something the DFFE rating does not. Designed in session 4; the parser patterns are a
first draft to tune against the real report from the past screening.
"""
import io
import re
from pathlib import Path

import yaml
from pypdf import PdfReader

THEME_MAP = Path(__file__).with_name("theme_map.yaml")
RATING = r"(Very High|High|Medium|Low)"
THEME_LINE = re.compile(rf"(?P<theme>[A-Z][A-Za-z ]+? Theme)\s*[:|\-]?\s*(?:sensitivity\s*)?{RATING}", re.IGNORECASE)
ASSESSMENT_LINE = re.compile(r"^\s*\d+\s+(?P<name>[A-Z][A-Za-z ,&\-]+(?:Assessment|Impact Assessment|Statement|Study))\s*$", re.MULTILINE)
ORDER = {"low": 0, "medium": 1, "high": 2, "very high": 3}


def extract_text(pdf: bytes) -> str:
    return "\n".join(page.extract_text() or "" for page in PdfReader(io.BytesIO(pdf)).pages)


def parse(text: str) -> dict:
    ratings: dict[str, str] = {}
    for m in THEME_LINE.finditer(text):
        theme = " ".join(w.capitalize() for w in m.group("theme").split())
        rating = m.group(2).title()
        if theme not in ratings or ORDER[rating.lower()] > ORDER[ratings[theme].lower()]:
            ratings[theme] = rating
    assessments = sorted({m.group("name").strip() for m in ASSESSMENT_LINE.finditer(text)})
    return {"ratings": ratings, "specialist_assessments": assessments}


def differences(dffe: dict, spatial_findings: list[dict], catalogue: dict) -> list[dict]:
    """Layers our GIS flags (site or buffer hit) whose DFFE theme is rated Low."""
    themes = yaml.safe_load(THEME_MAP.read_text())["themes"]
    name_by_id = {e["id"]: e["name"] for e in catalogue["layers"]}
    hits = {f["layer"] for f in spatial_findings if f["result"] in ("site_hit", "buffer_hit")}
    out = []
    for theme, layer_ids in themes.items():
        rating = dffe["ratings"].get(theme)
        flagged = [name_by_id[i] for i in layer_ids if name_by_id.get(i) in hits]
        if rating == "Low" and flagged:
            out.append({"theme": theme, "dffe_rating": rating, "gis_layers": flagged,
                        "note": "Our GIS buffer flags this theme; DFFE rates it Low. Noted for Gabby."})
    return out


def run(state: dict, pdf: bytes | None = None, catalogue: dict | None = None) -> dict:
    if pdf is None:
        return {"status": "waiting", "note": "DFFE screening report not yet in the folder (03 DFFE)"}
    parsed = parse(extract_text(pdf))
    spatial = state.get("specialist_results", {}).get("spatial", {}).get("findings", [])
    diffs = differences(parsed, spatial, catalogue) if catalogue and spatial else []
    return {"status": "done", "source": "DFFE screening report (03 DFFE)", **parsed, "differences": diffs}
