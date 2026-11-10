"""Report Composer: the screening report with a consolidation section and a proposed outcome.

The agent prepares, the team decides (technical plan, section 1): the outcome is a proposal for the
environmental rep, never a final go or no-go. Section order follows a draft; it is aligned to the team's
locked report template once Gabby shares it. [confirm]
"""
import io

from docx import Document
from docx.shared import Pt

SECTIONS = [
    "Summary and proposed outcome",
    "Project",
    "Compliance and KYC",
    "Spatial screening",
    "DFFE screening",
    "Consolidation: what was triggered",
    "For the environmental rep",
    "Sources and versions",
]


def propose_outcome(state: dict, results: dict) -> tuple[str, list[str]]:
    reasons = []
    spatial = results.get("spatial", {})
    for f in spatial.get("findings", []):
        if f.get("needs_human"):
            reasons.append(f"Spatial: {f['layer']} ({f['result'].replace('_', ' ')}, {f.get('reason', '')})")
    for d in results.get("dffe_interpreter", {}).get("differences", []):
        reasons.append(f"DFFE versus GIS: {d['theme']} rated {d['dffe_rating']}, GIS flags {', '.join(d['gis_layers'])}")
    if results.get("factcheck", {}).get("status") == "fail":
        reasons.append("Fact-check: findings without a source")
    if state.get("xco_decision") == "exception":
        reasons.append("Compliance: continued on an XCO exception")
    if spatial.get("status") == "stub":
        reasons.append("Spatial: the model has not run yet (catalogue not confirmed)")
    return ("conditional" if reasons else "go"), reasons


def _table(doc: Document, header: list[str], rows: list[list[str]]) -> None:
    t = doc.add_table(rows=1, cols=len(header))
    t.style = "Light Grid Accent 1"
    for i, h in enumerate(header):
        t.rows[0].cells[i].text = h
    for r in rows:
        cells = t.add_row().cells
        for i, v in enumerate(r):
            cells[i].text = "" if v is None else str(v)


def compose(state: dict, results: dict) -> dict:
    f = state["fields"]
    outcome, reasons = propose_outcome(state, results)
    doc = Document()
    doc.styles["Normal"].font.size = Pt(10)
    doc.add_heading(f"Environmental screening: {f.get('site_name')} ({f.get('site_id')})", level=0)
    doc.add_paragraph("DRAFT prepared by the screening agent. Proposed outcome for the environmental rep to decide.")

    doc.add_heading(SECTIONS[0], level=1)
    doc.add_paragraph(f"Proposed outcome: {outcome.upper()}")
    for r in reasons:
        doc.add_paragraph(r, style="List Bullet")

    doc.add_heading(SECTIONS[1], level=1)
    _table(doc, ["Field", "Value"], [[k, v] for k, v in f.items() if k not in ("spatial_data_file",)])

    doc.add_heading(SECTIONS[2], level=1)
    comp = state.get("compliance", {})
    doc.add_paragraph(f"Result: {comp.get('status', 'not run')}. Lists: {comp.get('list_versions', {})}.")
    if comp.get("issue"):
        doc.add_paragraph(f"Issue raised to EXCO: {comp['issue']}")
    if state.get("xco_decision"):
        d = state.get("xco_detail", {})
        doc.add_paragraph(f"EXCO decision: {state['xco_decision'].replace('_', ' ')}, by {d.get('by', '')} "
                          f"on {d.get('at', '')}. Grounds: {d.get('grounds') or 'none given'}.")
    # CK-D07, CK-D16: the KYC details stay in the separate check document, linked here.
    doc.add_paragraph(f"Full findings: Compliance and KYC check (annex), {comp.get('doc_url', 'not available')}.")

    doc.add_heading(SECTIONS[3], level=1)
    sp = results.get("spatial", {})
    doc.add_paragraph(f"Catalogue version {sp.get('catalogue_version')}. Status: {sp.get('status')}.")
    if sp.get("findings"):
        _table(doc, ["Layer", "Result", "Buffer (m)", "Distance (m)", "Source, date", "Rule"],
               [[x["layer"], x["result"], x["buffer_m"], x["distance_m"],
                 f"{x.get('source') or ''} {x.get('source_date') or ''}".strip(), x.get("reason")] for x in sp["findings"]])

    doc.add_heading(SECTIONS[4], level=1)
    dffe = results.get("dffe_interpreter")
    if not dffe:
        doc.add_paragraph("Not triggered: rooftop screening.")
    else:
        doc.add_paragraph(f"Status: {dffe.get('status')}.")
        if dffe.get("ratings"):
            _table(doc, ["Theme", "DFFE sensitivity"], [[k, v] for k, v in dffe["ratings"].items()])
        for a in dffe.get("specialist_assessments", []):
            doc.add_paragraph(a, style="List Bullet")

    doc.add_heading(SECTIONS[5], level=1)
    triggered = [x["layer"] for x in sp.get("findings", []) if x["result"] in ("site_hit", "buffer_hit")]
    doc.add_paragraph(f"Compliance: {comp.get('status', 'not run')}. "
                      f"Spatial layers triggered: {', '.join(triggered) or 'none'}. "
                      f"DFFE: {'not triggered' if not dffe else ', '.join(f'{k} {v}' for k, v in dffe.get('ratings', {}).items()) or dffe.get('status')}.")

    doc.add_heading(SECTIONS[6], level=1)
    for r in reasons or ["Nothing needs a human call."]:
        doc.add_paragraph(r, style="List Bullet")

    doc.add_heading(SECTIONS[7], level=1)
    doc.add_paragraph(f"Compliance rules {comp.get('rules_version')}; catalogue {sp.get('catalogue_version')}; "
                      f"fact-check {results.get('factcheck', {}).get('status')}.")

    buf = io.BytesIO()
    doc.save(buf)
    summary = f"Proposed outcome: {outcome.upper()}." + (f" {len(reasons)} point(s) for the environmental rep." if reasons else "")
    return {"status": "done", "outcome": outcome, "reasons": reasons, "summary": summary, "docx": buf.getvalue()}


def run(state: dict) -> dict:
    return compose(state, state.get("specialist_results", {}))
