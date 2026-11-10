"""The Compliance and KYC check document (CK-D07): a separate annex in the screening's SharePoint folder.

Sections follow the design board: verdict, project and customer, exclusion check, KYC findings, basis for the
verdict, and the EXCO decision once it is in. Personal data lives here and nowhere else (CK-D15).
"""
import io

from docx import Document
from docx.shared import Pt

FILENAME = "Compliance and KYC check.docx"
FOLDER = "04 Compliance"


def _table(doc, header: list[str], rows: list[list[str]]) -> None:
    t = doc.add_table(rows=1, cols=len(header))
    t.style = "Light Grid Accent 1"
    for i, h in enumerate(header):
        t.rows[0].cells[i].text = h
    for r in rows:
        cells = t.add_row().cells
        for i, v in enumerate(r):
            cells[i].text = "" if v is None else str(v)


def build(result: dict, fields: dict, decision: dict | None = None) -> bytes:
    doc = Document()
    doc.styles["Normal"].font.size = Pt(10)
    doc.add_heading(f"Compliance and KYC check: {fields.get('company_name', '')}", level=0)
    doc.add_paragraph(f"Screening {fields.get('site_name', '')} ({fields.get('site_id', '')}). Prepared by the "
                      f"Compliance and KYC agent on {result['checked_at']}. Annex to the screening report. "
                      "Contains personal information where a private individual was checked: do not forward.")

    doc.add_heading("1. Verdict", level=1)
    doc.add_paragraph(result["status"].upper()).runs[0].bold = True
    if result.get("issue"):
        doc.add_paragraph(f"Issue for EXCO: {result['issue']}")

    doc.add_heading("2. Project and customer", level=1)
    _table(doc, ["Field", "Value"], [
        ["Client", fields.get("company_name", "")],
        ["Registration", fields.get("company_registration", "")],
        ["Parent company", fields.get("parent_company", "") or "none"],
        ["Contract type", fields.get("contract_type", "") or "not stated"],
        ["Project", fields.get("project_description", "") or fields.get("project_type", "")],
        ["Funder", fields.get("funder", "") or "not stated"],
    ])

    doc.add_heading("3. Exclusion check", level=1)
    a = result["annexure"]
    doc.add_paragraph(f"Checked against {a['name']}, version {a['version']} ({a['criteria']} criteria)."
                      + (" Annexure A could not be read: the built-in fallback list was used. A person must check "
                         "Annexure A." if a.get("is_fallback") else ""))
    ex = [f for f in result["findings"] if f["kind"] == "exclusion"]
    if ex:
        _table(doc, ["Result", "Criterion", "Detail", "Source"],
               [[f["severity"].upper(), f["criterion_id"], f["detail"], f["source"]] for f in ex])
    else:
        doc.add_paragraph("No criterion applies.")

    doc.add_heading("4. KYC findings", level=1)
    if not result["kyc"]["ran"]:
        doc.add_paragraph(f"KYC not run: {result['kyc']['skipped_reason']}.")
    else:
        kyc = [f for f in result["findings"] if f["kind"] == "kyc"]
        if kyc:
            _table(doc, ["Result", "Entity", "Category", "Finding", "Source", "Date"],
                   [[f["severity"].upper(), f["entity"], f["category"], f["detail"], f["source"], f["source_date"]]
                    for f in kyc])
        else:
            doc.add_paragraph("No findings in the SearchWorks report or online research.")
        doc.add_paragraph(f"Contract type weighed as: {result['contract_type'].replace('_', ' ')}.")

    doc.add_heading("5. Basis for the verdict", level=1)
    for line in result["reasons"].splitlines():
        if line.strip():
            doc.add_paragraph(line.strip())

    doc.add_heading("6. EXCO decision", level=1)
    if decision:
        _table(doc, ["Decision", "By", "When", "Grounds", "Where"], [[
            decision.get("decision", "").replace("_", " "), decision.get("by", ""), decision.get("at", ""),
            decision.get("grounds", "") or "none given", decision.get("permalink", "") or decision.get("channel", "")]])
    elif result["status"] == "flag":
        doc.add_paragraph("Waiting for EXCO.")
    else:
        doc.add_paragraph("Not needed: clear.")

    doc.add_paragraph(f"Rules version {result['rules_version']}.")
    buf = io.BytesIO()
    doc.save(buf)
    return buf.getvalue()


def exco_message(fields: dict, summary: dict, doc_url: str) -> str:
    """CK-D09: what EXCO always asks for. No personal data (CK-D15)."""
    from specialists.compliance.privacy import redact

    contract = fields.get("contract_type") or "contract type not stated"
    project = fields.get("project_description") or fields.get("project_type") or "no description"
    return redact(
        f"*Compliance flag: {fields.get('company_name', '')}* ({fields.get('site_name', '')}, {fields.get('site_id', '')})\n"
        f"*Contract:* {contract}\n"
        f"*Project:* {project}\n"
        f"*Issue:* {summary['issue']}\n"
        f"*Check document:* {doc_url}\n"
        "Reply in this thread: an okay lets the screening continue as an exception; "
        "'not compliant' closes it. Grounds are logged when you give them."
    )


def add_decision(docx_bytes: bytes, decision: dict) -> bytes:
    """Append the EXCO decision to the saved document (the KYC details are not kept anywhere else to rebuild it)."""
    doc = Document(io.BytesIO(docx_bytes))
    doc.add_heading("EXCO decision (recorded)", level=1)
    _table(doc, ["Decision", "By", "When", "Grounds", "Where"], [[
        decision.get("decision", "").replace("_", " "), decision.get("by", ""), decision.get("at", ""),
        decision.get("grounds", "") or "none given", decision.get("permalink", "") or decision.get("channel", "")]])
    buf = io.BytesIO()
    doc.save(buf)
    return buf.getvalue()
