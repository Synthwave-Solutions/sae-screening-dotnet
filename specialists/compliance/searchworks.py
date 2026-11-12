"""KYC evidence from SearchWorks (CK-D05).

Two routes, same output (a list of KycHit):
- The report route, available today: the rep drops the SearchWorks PDF in the screening's "04 Compliance"
  folder, or the connectors service fetches it through the SearchWorks API once SearchWorks signs off (CK-D17).
- The model reads the report into findings with their page. Without a model configured, a keyword scan marks the
  report for a person to read, so nothing is silently treated as clear.
"""
import io
import re
from collections.abc import Callable
from dataclasses import dataclass
from string import Template

from pydantic import BaseModel

from specialists.compliance.prompts import load_prompt


@dataclass
class KycHit:
    entity_name: str
    category: str  # sanctions | embargoes | legal | social | environmental | esg | reliability
    source: str  # "SearchWorks report p.3", or the article URL
    registration: str | None = None
    summary: str = ""
    source_date: str = ""


class _Finding(BaseModel):
    entity_name: str
    registration: str | None
    category: str
    summary: str
    page_or_section: str


class _Report(BaseModel):
    findings: list[_Finding]


_KEYWORDS = {
    "sanctions": ["sanction", "ofac", "sdn list", "un security council"],
    "embargoes": ["embargo"],
    "legal": ["litigation", "lawsuit", "judgment", "judgement", "liquidation", "business rescue", "fraud"],
    "environmental": ["environmental offence", "pollution", "environmental authorisation"],
    "social": ["labour dispute", "human rights", "community protest"],
    "reliability": ["default", "adverse listing", "credit risk"],
}


def pdf_text(content: bytes) -> list[str]:
    from pypdf import PdfReader

    return [page.extract_text() or "" for page in PdfReader(io.BytesIO(content)).pages]


def keyword_scan(pages: list[str], entity_name: str, filename: str, registration: str | None = None) -> list[KycHit]:
    """Without a model: any category term on a page flags the report for a person to read (never silently clear)."""
    hits = []
    for category, words in _KEYWORDS.items():
        for no, text in enumerate(pages, 1):
            # per line: "Judgments: No record found." clears that line, not the whole page
            lines = [line for line in text.lower().splitlines() if "no record" not in line]
            if any(re.search(rf"\b{re.escape(w)}", line) for line in lines for w in words):
                hits.append(KycHit(entity_name, category, f"{filename} p.{no}", registration,
                                   summary=f"report mentions {category} terms, to be read by a person"))
                break
    return hits


def read_report(content: bytes, filename: str, entities: list, parse: Callable | None = None) -> list[KycHit]:
    pages = pdf_text(content) if filename.lower().endswith(".pdf") else [content.decode("utf-8", "replace")]
    if parse is None:
        return [h for e in entities for h in keyword_scan(pages, e.name, filename, e.registration)]
    report = "\n\n".join(f"[page {i}]\n{t}" for i, t in enumerate(pages, 1))
    prompt = Template(load_prompt("kyc_report.md")).substitute(
        entities="\n".join(f"- {e.name} ({e.role}), registration {e.registration or 'unknown'}" for e in entities),
        filename=filename, report=report[:180_000])
    out: _Report = parse(prompt, _Report)
    return [KycHit(f.entity_name, f.category.lower(), f"{filename} {f.page_or_section}", f.registration, f.summary)
            for f in out.findings]
