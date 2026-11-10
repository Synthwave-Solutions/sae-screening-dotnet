"""Tavily web search and extract (session 3 follow-up): online research for the Compliance & KYC agent.

Works with any model provider (the Foundry web search tool is basic-only on Azure and absent on the Azure
OpenAI fallback). Queries go to Tavily, an external service: they carry company names and activities, never
personal data (privacy.redact runs on every query, and private individuals are not researched online).
API: POST https://api.tavily.com/search and /extract, Authorization: Bearer <key> (Key Vault: tavily-api-key).
"""
import os

import httpx

from connectors.auth import secret

API = os.getenv("TAVILY_API_URL", "https://api.tavily.com")


def configured() -> bool:
    return bool(os.getenv("TAVILY_API_KEY") or os.getenv("TAVILY_ENABLED", "").lower() == "true")


def _post(path: str, body: dict, timeout: float = 60) -> dict:
    r = httpx.post(f"{API}{path}", json=body, timeout=timeout,
                   headers={"Authorization": f"Bearer {secret('tavily-api-key')}"})
    r.raise_for_status()
    return r.json()


def search(query: str, max_results: int = 8, topic: str = "general", include_domains: list[str] | None = None,
           exclude_domains: list[str] | None = None, time_range: str | None = None,
           depth: str = "advanced") -> list[dict]:
    from specialists.compliance.privacy import redact

    body = {"query": redact(query)[:400], "max_results": max(1, min(max_results, 20)), "topic": topic,
            "search_depth": depth, "include_published_date": True, "country": "south africa" if topic == "general" else None}
    if include_domains:
        body["include_domains"] = include_domains
    if exclude_domains:
        body["exclude_domains"] = exclude_domains
    if time_range:
        body["time_range"] = time_range
    body = {k: v for k, v in body.items() if v is not None}
    data = _post("/search", body)
    return [{"title": r.get("title", ""), "url": r["url"], "content": r.get("content", ""),
             "published_date": r.get("published_date"), "score": r.get("score")} for r in data.get("results", [])]


def extract(urls: list[str], query: str | None = None) -> list[dict]:
    body = {"urls": urls[:20], "format": "markdown", "extract_depth": "basic"}
    if query:
        body["query"] = query
    data = _post("/extract", body, timeout=90)
    out = [{"url": r["url"], "content": (r.get("raw_content") or "")[:20000]} for r in data.get("results", [])]
    out += [{"url": f["url"], "error": f.get("error", "failed")} for f in data.get("failed_results", [])]
    return out
