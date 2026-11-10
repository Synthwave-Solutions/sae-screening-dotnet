"""The spatial findings document (session 3): a checklist of yes or no per layer with the attribute that
matters, the risk, what it triggers in Appendix B, and the focus for an on-site investigation.

It prepares, it does not decide: a desktop hit can be wrong (a dam classified as a wetland), so a high-risk
item is a point for the on-site investigation, not a no-go.
"""
import io
from pathlib import Path

import yaml
from docx import Document
from docx.shared import Pt

FILENAME = "Spatial findings.docx"
FOLDER = "02 Spatial"
TRIGGERS_PATH = Path(__file__).with_name("triggers.yaml")


def load_triggers(path: Path = TRIGGERS_PATH) -> dict:
    return {t["id"]: t for t in (yaml.safe_load(path.read_text()) or {}).get("triggers") or []}


def _table(doc, header, rows):
    t = doc.add_table(rows=1, cols=len(header))
    t.style = "Light Grid Accent 1"
    for i, h in enumerate(header):
        t.rows[0].cells[i].text = h
    for r in rows:
        cells = t.add_row().cells
        for i, v in enumerate(r):
            cells[i].text = "" if v is None else str(v)


def build(result: dict, fields: dict) -> bytes:
    findings = result.get("findings", [])
    triggers = load_triggers()
    doc = Document()
    doc.styles["Normal"].font.size = Pt(10)
    doc.add_heading(f"Spatial findings: {fields.get('site_name', '')} ({fields.get('site_id', '')})", level=0)
    doc.add_paragraph(f"Prepared by the Spatial Analysis agent. Layer catalogue version {result.get('catalogue_version')}. "
                      f"Screening type {fields.get('screening_type', '')}. Desktop level: every hit is to be verified.")
    if result.get("status") != "done":
        doc.add_paragraph(f"The spatial model did not run: {result.get('note', result.get('status'))}.")

    doc.add_heading("1. Checklist per layer", level=1)
    _table(doc, ["Layer", "Hit", "Distance (m)", "Buffer (m)", "Attribute", "Risk", "Source, date"], [[
        f["layer"], {"site_hit": "yes, on site", "buffer_hit": "yes, in buffer", "no_hit": "no"}.get(f["result"], f["result"]),
        f.get("distance_m"), f.get("buffer_m"), "; ".join(", ".join(f"{k}: {v}" for k, v in a.items()) for a in f.get("attributes", [])),
        f.get("risk"), f"{f.get('source') or ''} {f.get('source_date') or ''}".strip()] for f in findings])

    doc.add_heading("2. Focus for an on-site investigation", level=1)
    high = [f for f in findings if f.get("on_site_check")]
    if high:
        for f in high:
            doc.add_paragraph(f"{f['layer']}: {f.get('meaning') or 'high risk by attribute'}. Verify on site before "
                              "proceeding; a fatal flaw assessment may be needed.", style="List Bullet")
    else:
        doc.add_paragraph("No high-risk item by the attribute rules.")

    doc.add_heading("3. Appendix B: what this triggers", level=1)
    ids = sorted({t for f in findings if f["result"] in ("site_hit", "buffer_hit") for t in f.get("triggers", [])})
    if ids:
        _table(doc, ["Trigger", "Requirement", "Legislation"],
               [[triggers.get(i, {}).get("name", i), triggers.get(i, {}).get("requirement", "[confirm]"),
                 triggers.get(i, {}).get("legislation", "")] for i in ids])
    else:
        doc.add_paragraph("No trigger set. Trigger mapping per layer comes from Gabby's table [confirm].")

    doc.add_heading("4. For the environmental rep", level=1)
    for f in [f for f in findings if f.get("needs_human")] or []:
        doc.add_paragraph(f"{f['layer']}: {f['reason'] or f['result']}", style="List Bullet")
    if not any(f.get("needs_human") for f in findings):
        doc.add_paragraph("Nothing needs a human call.")
    buf = io.BytesIO()
    doc.save(buf)
    return buf.getvalue()
