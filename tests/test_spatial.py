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
    assert len(findings) == 15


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


def test_session_3_buffers_are_in_the_catalogue_and_nothing_else_is_guessed():
    cat = {e["id"]: e for e in load_catalogue()["layers"]}
    assert cat["rivers"]["buffer_m"] == 100 and cat["wetlands"]["buffer_m"] == 500
    assert cat["cumulative"]["buffer_m"] == 30000
    assert cat["rivers"]["hit_rule"] is None  # the rule is Gabby's to give


def test_province_files_only_apply_in_their_province():
    cat = configured(load_catalogue(), cba={"scope": "province", "province": "Free State"})
    cat["layers"].append({"id": "provinces", "name": "Provinces"})
    provinces = [(box(-1000, -1000, 1000, 1000), {"province": "Northern Cape"})]
    findings = run_model(box(0, 0, 100, 100), "ground_mount", cat, {"provinces": provinces})
    cba = next(f for f in findings if f["layer"] == "Critical biodiversity areas")
    assert cba["result"] == "not_applicable" and "Northern Cape" in cba["reason"]
    assert all(f["layer"] != "Provinces" for f in findings)


def test_attribute_rules_set_the_risk_and_a_high_risk_is_an_on_site_check_not_a_stop():
    cat = configured(load_catalogue(), cba={"hit_rule": "note", "attribute": "category",
                                            "attribute_rules": {"CBA 1": "high", "Degraded": "negligible"}})
    site = box(0, 0, 100, 100)
    high = run_model(site, "ground_mount", cat, {"cba": [(box(50, 50, 150, 150), {"category": "CBA 1"})]})
    low = run_model(site, "ground_mount", cat, {"cba": [(box(50, 50, 150, 150), {"category": "Degraded"})]})
    h = next(f for f in high if f["layer"] == "Critical biodiversity areas")
    lo = next(f for f in low if f["layer"] == "Critical biodiversity areas")
    assert h["risk"] == "high" and h["on_site_check"] and h["needs_human"]
    assert lo["risk"] == "negligible" and not lo["on_site_check"] and not lo["needs_human"]


def test_spatial_findings_document():
    import io

    from docx import Document

    from specialists.spatial import document

    cat = configured(load_catalogue(), cba={"attribute": "category", "attribute_rules": {"CBA 1": "high"}})
    findings = run_model(box(0, 0, 100, 100), "ground_mount", cat,
                         {"cba": [(box(50, 50, 150, 150), {"category": "CBA 1"})]})
    doc = Document(io.BytesIO(document.build({"status": "done", "catalogue_version": "t", "findings": findings},
                                             {"site_name": "Test", "site_id": "1", "screening_type": "ground_mount"})))
    text = "\n".join(p.text for p in doc.paragraphs)
    assert "Focus for an on-site investigation" in text and "Critical biodiversity areas" in text
    assert doc.tables[0].rows[1].cells[1].text == "yes, on site"
