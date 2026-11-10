"""The tools the agents can call while they work: web research (Tavily), SharePoint search and read, and
SearchWorks lookups. Each tool goes through the connectors service, which holds the credentials.

Guards: web queries are redacted (no ID numbers, emails or phones); SharePoint reading is limited to the
research folders (SHAREPOINT_RESEARCH_PATHS); tool output is capped so one document cannot flood the context.
"""
import json
from collections.abc import Callable
from dataclasses import dataclass

LIMIT = 12_000


@dataclass
class Tool:
    name: str
    description: str
    schema: dict
    handler: Callable[..., object]

    def call(self, args: dict) -> str:
        try:
            out = self.handler(**args)
        except Exception as exc:  # noqa: BLE001  the model gets the error and can try something else
            return f"error: {type(exc).__name__}: {exc}"[:1000]
        text = out if isinstance(out, str) else json.dumps(out, default=str)
        return text if len(text) <= LIMIT else text[:LIMIT] + "\n[... truncated]"


def _obj(props: dict, required: list[str]) -> dict:
    return {"type": "object", "properties": props, "required": required, "additionalProperties": False}


def web_search(c) -> Tool:
    def h(query: str, topic: str = "general", max_results: int = 8):
        from specialists.compliance.privacy import redact

        return c.web_search(redact(query), max_results=max_results, topic=topic)

    return Tool("web_search",
                "Search the web (Tavily). Returns title, url, content snippet and published date per result. "
                "Use 'news' for recent events about a company.",
                _obj({"query": {"type": "string"}, "topic": {"type": "string", "enum": ["general", "news"]},
                      "max_results": {"type": "integer", "minimum": 1, "maximum": 20}}, ["query"]), h)


def web_extract(c) -> Tool:
    return Tool("web_extract", "Read the full text of up to 5 web pages found with web_search.",
                _obj({"urls": {"type": "array", "items": {"type": "string"}, "maxItems": 5},
                      "query": {"type": "string", "description": "what you are looking for on the pages"}}, ["urls"]),
                lambda urls, query=None: c.web_extract(urls[:5], query))


def sharepoint_search(c) -> Tool:
    return Tool("sharepoint_search",
                "Search Solar Africa's screening SharePoint (file names and content) in the folders the agent may "
                "read: the screenings and the knowledge folders (Annexure A, exclusion criteria, method notes).",
                _obj({"query": {"type": "string"}}, ["query"]), lambda query: c.sharepoint_search(query))


def sharepoint_read(c) -> Tool:
    return Tool("sharepoint_read", "Read a document from SharePoint as text (Word, PDF, text). Use a path from sharepoint_search.",
                _obj({"path": {"type": "string"}}, ["path"]), lambda path: c.sharepoint_read_text(path))


def searchworks_lookup(c) -> Tool:
    def h(name: str):
        got = c.searchworks("company_lookup", name)
        return got[1].decode("utf-8", "replace") if got else "no SearchWorks result (not configured or no match)"

    return Tool("searchworks_company_lookup",
                "Look a company up in SearchWorks (CIPC) by name, to find its registration number and status.",
                _obj({"name": {"type": "string"}}, ["name"]), h)


def research_tools(c, sharepoint: bool = True, searchworks: bool = False) -> list[Tool]:
    tools = [web_search(c), web_extract(c)]
    if sharepoint:
        tools += [sharepoint_search(c), sharepoint_read(c)]
    if searchworks:
        tools.append(searchworks_lookup(c))
    return tools
