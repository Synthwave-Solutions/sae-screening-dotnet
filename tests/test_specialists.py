import io

from docx import Document

from specialists.dffe_interpreter.agent import differences, parse
from specialists.factcheck.agent import check
from specialists.intake_triage.agent import check as intake_check
from specialists.report.agent import compose
from specialists.spatial.runner import load_catalogue
from tests.conftest import FIELDS, KML, POINT_KML

DFFE_TEXT = """
Agriculture Theme High
Aquatic Biodiversity Theme Low
Terrestrial Biodiversity Theme Very High
Animal Species Theme Medium
Specialist assessments identified
1 Terrestrial Biodiversity Impact Assessment
2 Agricultural Agro-Ecosystem Specialist Assessment
"""


def test_intake_a_missing_contract_type_does_not_block_but_a_missing_footprint_does():  # R-005
    f = {k: v for k, v in FIELDS.items() if k not in ("contract_type", "project_description", "building_age")}
    out = intake_check(f, ("site.kml", KML))
    assert out["missing"] == [] and out["crs"] == "EPSG:32734"
    del f["footprint"]
    assert intake_check(f, ("site.kml", KML))["missing"] == ["footprint"]


def test_intake_point_and_unreadable_file():
    assert any("polygon" in m for m in intake_check(dict(FIELDS), ("p.kml", POINT_KML))["missing"])
    assert any("spatial_data" in m for m in intake_check(dict(FIELDS), ("x.kml", b"not xml"))["missing"])
    assert any("unsupported" in m for m in intake_check(dict(FIELDS), ("x.dwg", b"..."))["missing"])


def test_dffe_parse_and_difference_with_gis():
    parsed = parse(DFFE_TEXT)
    assert parsed["ratings"]["Aquatic Biodiversity Theme"] == "Low"
    assert parsed["ratings"]["Terrestrial Biodiversity Theme"] == "Very High"
    assert "Terrestrial Biodiversity Impact Assessment" in parsed["specialist_assessments"]
    findings = [{"layer": "Wetlands", "result": "buffer_hit"}]
    diffs = differences(parsed, findings, load_catalogue())
    assert diffs and diffs[0]["theme"] == "Aquatic Biodiversity Theme"


def test_factcheck_catches_unsourced_spatial_finding():
    out = check({"spatial": {"findings": [{"layer": "Wetlands", "result": "no_hit", "source": None}]}})
    assert out["status"] == "fail"


def test_report_is_a_word_document_with_all_sections():
    state = {"fields": dict(FIELDS), "compliance": {"status": "clear", "findings": [], "list_versions": {}}}
    out = compose(state, {"spatial": {"status": "stub", "catalogue_version": "draft"}})
    heads = [p.text for p in Document(io.BytesIO(out["docx"])).paragraphs if p.style.name.startswith("Heading")]
    assert "Consolidation: what was triggered" in heads and out["outcome"] == "conditional"
