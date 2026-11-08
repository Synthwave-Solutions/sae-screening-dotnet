"""Brain dump pipeline (proposal of 10 November): collect, transcribe, extract, draft, review. In-tenant (ADR-21).

    uv run python -m scripts.generate_prompts --recordings "Design/Recordings" --design-folder "Design/Drafts"

Collect, reuse of existing transcripts, and drafting the Word documents are wired to Graph.
Transcribing new audio and the extraction call use the model deployment chosen under brain dump decision 01
(region and model): `extract` raises until Kyle and Geoff have chosen it. KYC documents and personal data
are excluded from the run (decision 03): files in folders named like KYC are skipped.
"""
import argparse
import io
import json
import re
from dataclasses import asdict, dataclass, field

from docx import Document

AGENTS = ["compliance", "spatial", "coordinator"]  # first run: Compliance and Spatial (decision 05)
TRANSCRIPT_EXT = (".vtt", ".txt", ".srt", ".docx")
AUDIO_EXT = (".m4a", ".mp3", ".wav", ".mp4")
EXCLUDE = re.compile(r"kyc|personal|id[\s_-]?doc", re.IGNORECASE)

EXTRACTION_TEMPLATE = {
    "rules": "Each decision rule the speaker applies, as 'if ... then ...'.",
    "thresholds": "Every number with its unit: buffers, distances, scores.",
    "terms": "Domain terms with the meaning the team uses.",
    "exceptions": "Cases where the speaker says the normal rule does not apply.",
    "open_questions": "Anything ambiguous, to ask the owner.",
}


@dataclass
class Item:
    agent: str
    kind: str  # a key of EXTRACTION_TEMPLATE
    text: str
    source_file: str
    timestamp: str  # every item carries file and timestamp, so the owner can check it in seconds


@dataclass
class Draft:
    agent: str
    items: list[Item] = field(default_factory=list)


def collect(recordings_path: str) -> list[str]:
    """Read-only listing of the recordings folder through Graph (Sites.Selected)."""
    from connectors import sharepoint

    names = sharepoint.list_files(recordings_path)
    return [n for n in names if n.lower().endswith(TRANSCRIPT_EXT + AUDIO_EXT) and not EXCLUDE.search(n)]


def _vtt_segments(text: str) -> list[dict]:
    segs, stamp = [], "00:00:00"
    for line in text.splitlines():
        m = re.match(r"(\d{2}:\d{2}:\d{2})[.,]\d{3}\s+-->", line)
        if m:
            stamp = m.group(1)
        elif line.strip() and not line.strip().isdigit() and line.strip() != "WEBVTT":
            segs.append({"t": stamp, "text": line.strip()})
    return segs


def transcribe(recordings_path: str, name: str) -> list[dict]:
    """Reuse an existing transcript (Teams VTT, text, Word). New audio: Azure AI Speech, decision 01."""
    from connectors import sharepoint

    raw = sharepoint.read_file(recordings_path, name)
    low = name.lower()
    if low.endswith((".vtt", ".srt")):
        return _vtt_segments(raw.decode("utf-8", "replace"))
    if low.endswith(".txt"):
        return [{"t": "", "text": line} for line in raw.decode("utf-8", "replace").splitlines() if line.strip()]
    if low.endswith(".docx"):
        return [{"t": "", "text": p.text} for p in Document(io.BytesIO(raw)).paragraphs if p.text.strip()]
    raise NotImplementedError("new audio needs Azure AI Speech in the region chosen under decision 01")


def extract(agent: str, segments: list[dict], source_file: str) -> list[Item]:
    """The Foundry deployment chosen under decision 01, prompted with EXTRACTION_TEMPLATE for this agent.
    Must return items with the file and the timestamp of the sentence they came from."""
    raise NotImplementedError("decision 01: region and model deployment, Kyle and Geoff")


def draft_docs(drafts: list[Draft], design_folder: str) -> list[str]:
    """Per agent one Word document: instructions draft, knowledge, open questions. Gabby edits and approves."""
    from connectors import sharepoint

    urls = []
    for d in drafts:
        doc = Document()
        doc.add_heading(f"{d.agent.capitalize()} agent: drafted from the recordings", level=0)
        doc.add_paragraph("DRAFT for review. Every line carries the file and the time it came from. "
                          "Edit in place; only the approved version becomes the agent's instructions.")
        for kind, meaning in EXTRACTION_TEMPLATE.items():
            doc.add_heading(kind.replace("_", " ").capitalize(), level=1)
            doc.add_paragraph(meaning).italic = True
            for it in [i for i in d.items if i.kind == kind]:
                doc.add_paragraph(f"{it.text}  [{it.source_file} {it.timestamp}]", style="List Bullet")
        buf = io.BytesIO()
        doc.save(buf)
        urls.append(sharepoint.upload_file(design_folder, f"{d.agent} agent draft.docx", buf.getvalue()))
        sharepoint.upload_file(design_folder, f"{d.agent} agent items.json",
                               json.dumps([asdict(i) for i in d.items], indent=2).encode())
    return urls


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--recordings", required=True, help="SharePoint path of the recordings folder")
    ap.add_argument("--design-folder", required=True, help="SharePoint path where drafts are written")
    ap.add_argument("--agents", nargs="*", default=AGENTS)
    a = ap.parse_args()
    drafts = {agent: Draft(agent) for agent in a.agents}
    for name in collect(a.recordings):
        segments = transcribe(a.recordings, name)
        for agent in a.agents:
            drafts[agent].items += extract(agent, segments, name)
    print("\n".join(draft_docs(list(drafts.values()), a.design_folder)))


if __name__ == "__main__":
    main()
