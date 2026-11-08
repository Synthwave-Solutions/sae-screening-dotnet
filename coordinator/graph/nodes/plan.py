"""Build the plan the rep approves: project summary, compliance approach, spatial model, DFFE yes or no."""
import io

from docx import Document

from coordinator import llm
from coordinator.graph.deps import Deps
from specialists.compliance.agent import load_rules
from specialists.spatial.runner import load_catalogue

SYSTEM = (
    "You write the screening plan for Solar Africa Energy's environmental team. Plain English, short. "
    "State only what the request fields support; mark anything uncertain as 'to confirm'."
)


def plan_sections(state: dict) -> list[tuple[str, str]]:
    f = state["fields"]
    ground = f.get("screening_type") == "ground_mount"
    rules, catalogue = load_rules(), load_catalogue()
    layers = ", ".join(e["name"] for e in catalogue["layers"])
    return [
        ("Project summary", (f"{f.get('site_name')} ({f.get('site_id')}), {f.get('screening_type')}, "
                            f"client {f.get('company_name')}, footprint {f.get('footprint')}.")),
        ("Compliance and KYC", (f"Exclusion check always, KYC if needed, before anything else. Applies to "
                               f"{' and '.join(rules['apply_to'])}. Rules version {rules['version']}.")),
        ("Spatial model", f"Standard model, catalogue version {catalogue['version']}: {layers}."),
        ("DFFE", "Triggered: ground mount, the DFFE screening report is read." if ground
                 else "Not triggered: rooftop screening."),
    ]


def plan(state: dict, deps: Deps) -> dict:
    revision = state.get("plan_revision", 0) + 1
    sections = plan_sections(state)
    if llm.is_configured():
        draft = "\n\n".join(f"{h}\n{b}" for h, b in sections)
        if state.get("plan_feedback"):
            draft += f"\n\nRep feedback on the previous version:\n{state['plan_feedback']}"
        sections = [("Plan", llm.complete(SYSTEM, f"Tighten this plan, keep the four headings:\n\n{draft}"))]

    doc = Document()
    doc.add_heading(f"Screening plan: {state['fields'].get('site_name')} (v{revision})", level=1)
    for heading, body in sections:
        doc.add_heading(heading, level=2)
        doc.add_paragraph(body)
    buf = io.BytesIO()
    doc.save(buf)
    url = deps.connectors.upload_file(state["folder_path"], f"Screening plan v{revision}.docx", buf.getvalue())
    return {"plan_doc_url": url, "plan_revision": revision, "events": [f"plan: v{revision} written"]}
