"""Brain dump pipeline (proposal of 10 November): collect, transcribe, extract, draft, review. In-tenant (ADR-21).

Steps 1, 4 and 5 are wired to Graph. Step 2 and 3 call the model deployment chosen under
brain dump decision 01 (region and model), so they are left as explicit hooks until Kyle and Geoff decide.
KYC documents and personal data are excluded from the run (decision 03).
"""
import argparse
from dataclasses import dataclass, field

AGENTS = ["coordinator", "compliance", "spatial"]  # first run: Compliance and Spatial (decision 05)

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
    kind: str
    text: str
    source_file: str
    timestamp: str  # every item carries file and timestamp, so the owner can check it in seconds


@dataclass
class Draft:
    agent: str
    items: list[Item] = field(default_factory=list)


def collect(recordings_path: str) -> list[str]:
    """Read-only listing of the recordings folder through Graph (Sites.Selected)."""
    raise NotImplementedError("wire to connectors.sharepoint once the app registration is in place")


def transcribe(file_path: str) -> list[dict]:
    """Reuse an existing transcript; otherwise Azure AI Speech in the client tenant."""
    raise NotImplementedError("decision 01: region and deployment")


def extract(agent: str, transcript: list[dict]) -> list[Item]:
    """Foundry deployment chosen under decision 01, with EXTRACTION_TEMPLATE per agent."""
    raise NotImplementedError("decision 01: region and model")


def draft_docs(drafts: list[Draft], design_folder: str) -> list[str]:
    """Per agent: instructions, knowledge file and questions, as Word documents in the design folder."""
    raise NotImplementedError("written after extract() is decided")


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--recordings", required=True, help="SharePoint path of the recordings folder")
    ap.add_argument("--design-folder", required=True, help="SharePoint path where drafts are written")
    ap.add_argument("--agents", nargs="*", default=AGENTS)
    a = ap.parse_args()
    files = collect(a.recordings)
    drafts = {agent: Draft(agent) for agent in a.agents}
    for f in files:
        transcript = transcribe(f)
        for agent in a.agents:
            drafts[agent].items += extract(agent, transcript)
    print(draft_docs(list(drafts.values()), a.design_folder))


if __name__ == "__main__":
    main()
