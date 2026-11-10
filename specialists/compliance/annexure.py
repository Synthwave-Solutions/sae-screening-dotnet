"""Annexure A, the exclusion list (CK-D02): read it from the SharePoint folder, version it, structure it.

Accepts YAML (structured), Word, PDF or plain text. Word, PDF and text are split into criteria: one per
numbered item, bullet or table row. The version is the file name plus a content hash, so every check records
exactly which list it used, even when nobody bumps a version number.
"""
import hashlib
import io
import re
from dataclasses import asdict, dataclass, field

import yaml


@dataclass
class Criterion:
    id: str
    text: str
    keywords: list[str] = field(default_factory=list)


@dataclass
class Annexure:
    name: str
    version: str
    criteria: list[Criterion]
    is_fallback: bool = False

    def as_dict(self) -> dict:
        return asdict(self)


_ITEM = re.compile(r"^\s*(?:\(?[0-9]{1,3}(?:\.[0-9]{1,3})*[.)]|\(?[a-z][.)]|[-*•])\s+(.+)$", re.IGNORECASE)


def _version(filename: str, content: bytes) -> str:
    return f"{filename} sha256:{hashlib.sha256(content).hexdigest()[:12]}"


def _lines_to_criteria(lines: list[str]) -> list[Criterion]:
    items: list[str] = []
    for raw in lines:
        line = raw.strip()
        if not line:
            continue
        m = _ITEM.match(line)
        if m:
            items.append(m.group(1).strip())
        elif items and not line.endswith(":") and len(line) > 3 and line[0].islower():
            items[-1] += " " + line  # continuation of the previous item
    if not items:  # no numbering at all: one criterion per substantial line
        items = [x.strip() for x in lines if len(x.strip()) > 12]
    return [Criterion(id=f"A{i}", text=t) for i, t in enumerate(items, 1)]


def _docx_lines(content: bytes) -> list[str]:
    from docx import Document

    doc = Document(io.BytesIO(content))
    lines = []
    for p in doc.paragraphs:
        text = p.text.strip()
        if not text:
            continue
        is_list = "List" in (p.style.name or "") or p._p.pPr is not None and p._p.pPr.numPr is not None
        lines.append(f"- {text}" if is_list and not _ITEM.match(text) else text)
    for table in doc.tables:
        for row in table.rows[1:]:  # first row is the header
            cells = [c.text.strip() for c in row.cells if c.text.strip()]
            if cells:
                lines.append("- " + ": ".join(dict.fromkeys(cells)))
    return lines


def _pdf_lines(content: bytes) -> list[str]:
    from pypdf import PdfReader

    return [line for page in PdfReader(io.BytesIO(content)).pages for line in (page.extract_text() or "").splitlines()]


def load(content: bytes, filename: str) -> Annexure:
    name = filename.rsplit("/", 1)[-1]
    lower = name.lower()
    if lower.endswith((".yaml", ".yml")):
        data = yaml.safe_load(content) or {}
        criteria = [Criterion(id=str(c.get("id", f"A{i}")), text=c["text"], keywords=list(c.get("keywords", [])))
                    for i, c in enumerate(data.get("criteria", []), 1)]
        return Annexure(data.get("name", name), str(data.get("version") or _version(name, content)), criteria)
    if lower.endswith(".docx"):
        lines = _docx_lines(content)
    elif lower.endswith(".pdf"):
        lines = _pdf_lines(content)
    else:
        lines = content.decode("utf-8", errors="replace").splitlines()
    return Annexure(name, _version(name, content), _lines_to_criteria(lines))


def fallback(rules: dict) -> Annexure:
    fb = rules["annexure_a"]["fallback"]
    criteria = [Criterion(id=c["id"], text=c["text"], keywords=list(c.get("keywords", []))) for c in fb["criteria"]]
    return Annexure(fb["name"], fb["version"], criteria, is_fallback=True)
