"""Plain text from the documents the agents read: Word, PDF, text, Markdown, CSV, JSON, YAML."""
import io

TEXT_TYPES = (".txt", ".md", ".csv", ".json", ".yaml", ".yml", ".kml", ".xml", ".html")


def to_text(content: bytes, filename: str, limit: int = 60_000) -> str:
    name = filename.lower()
    if name.endswith(".docx"):
        from docx import Document

        doc = Document(io.BytesIO(content))
        parts = [p.text for p in doc.paragraphs if p.text.strip()]
        for t in doc.tables:
            parts += [" | ".join(c.text.strip() for c in row.cells) for row in t.rows]
        text = "\n".join(parts)
    elif name.endswith(".pdf"):
        from pypdf import PdfReader

        text = "\n\n".join(f"[page {i}]\n{p.extract_text() or ''}" for i, p in enumerate(PdfReader(io.BytesIO(content)).pages, 1))
    elif name.endswith(TEXT_TYPES):
        text = content.decode("utf-8", errors="replace")
    else:
        return f"[{filename}: this file type cannot be read as text]"
    return text if len(text) <= limit else text[:limit] + f"\n[... truncated at {limit} characters]"
