import copy

import pytest
from shapely.geometry import Point, box

from specialists.spatial.runner import SiteGeometryError, load_catalogue, run_model


def configured(catalogue, **overrides):
    cat = copy.deepcopy(catalogue)
    for e in cat["layers"]:
        e.update(buffer_m=500, hit_rule="flag", attribute="type", rooftop="applies", source="test", source_date="2026")
        e.update(overrides.get(e["id"], {}))
    return cat


def test_draft_catalogue_never_guesses_a_buffer():
    findings = run_model(box(0, 0, 100, 100), "ground_mount", load_catalogue(), {})
    assert {f["result"] for f in findings} == {"not_configured"}
    assert all(f["needs_human"] for f in findings)
    assert len(findings) == 14


def test_buffer_hit_records_what_it_read_and_applied():
    site = box(0, 0, 100, 100)
    wetland = (box(300, 0, 400, 100), {"type": "seep"})  # 200 m away, inside the 500 m buffer
    findings = run_model(site, "ground_mount", configured(load_catalogue()), {"wetlands": [wetland]})
    w = next(f for f in findings if f["layer"] == "Wetlands")
    assert w["result"] == "buffer_hit" and w["distance_m"] == 200.0 and w["buffer_m"] == 500
    assert w["attributes"] == [{"type": "seep"}] and w["needs_human"] is True
    others = [f for f in findings if f["layer"] != "Wetlands"]
    assert {f["result"] for f in others} == {"layer_missing"}  # every layer still runs and is reported


def test_rooftop_marks_not_applicable_by_rule():
    cat = configured(load_catalogue(), wetlands={"rooftop": "not_applicable"})
    findings = run_model(box(0, 0, 10, 10), "rooftop", cat, {})
    assert next(f for f in findings if f["layer"] == "Wetlands")["result"] == "not_applicable"


def test_a_point_is_not_a_site():
    with pytest.raises(SiteGeometryError):
        run_model(Point(0, 0), "ground_mount", load_catalogue(), {})
