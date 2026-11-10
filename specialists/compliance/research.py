"""Online research for the KYC check (CK-D05): news, sanctions, embargoes, legal concerns.

Runs through the model's web search tool inside Solar Africa's Foundry deployment. Every finding keeps its URL
and date; a finding the model rates low confidence (possibly another company) becomes a note, not a flag.
"""
import json
import re
from collections.abc import Callable
from string import Template

from specialists.compliance.prompts import load_prompt
from specialists.compliance.searchworks import KycHit

ResearchFn = Callable[[str, int], tuple[str, list[dict]]]  # (prompt, max_uses) -> (text, sources)


def _last_json(text: str) -> dict:
    for m in reversed(list(re.finditer(r"\{", text))):
        try:
            return json.loads(text[m.start():text.rfind("}") + 1])
        except ValueError:
            continue
    return {"findings": []}


class OnlineResearch:
    def __init__(self, research: ResearchFn, rules: dict) -> None:
        self._research = research
        self._cfg = rules["kyc"]["online_research"]
        self._categories = set(rules["kyc"]["categories"])

    def check(self, entity, context: str = "") -> list[KycHit]:
        trusted, ignore = self._cfg.get("trusted_sources") or [], self._cfg.get("ignore_sources") or []
        hint = (f"Prefer these sources: {', '.join(trusted)}. " if trusted else "") + (
            f"Ignore these sources: {', '.join(ignore)}." if ignore else "")
        prompt = Template(load_prompt("research.md")).substitute(
            entity=entity.name, registration=entity.registration or "unknown", role=entity.role,
            context=context or "a solar energy project", sources_hint=hint)
        text, sources = self._research(prompt, int(self._cfg.get("max_searches", 8)))
        searched = {s["url"] for s in sources}
        hits = []
        for f in _last_json(text).get("findings", []):
            category = str(f.get("category", "")).lower()
            url = f.get("source_url", "")
            if category not in self._categories or not url:
                continue  # no source, no finding
            hit = KycHit(entity.name, category, url, None, f.get("summary", ""), f.get("source_date", ""))
            if f.get("confidence") == "low" or (searched and url not in searched):
                hit.summary = f"[unconfirmed] {hit.summary}"
            hits.append(hit)
        return hits
