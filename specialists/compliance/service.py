"""Wires the Compliance & KYC agent to the outside world: SharePoint (Annexure A, the SearchWorks report, the
check document), the model (reading, research, reasons) and the settings. Used by the Coordinator node and by
the monitoring job, so both run exactly the same check.
"""
import logging
import posixpath
import re

from coordinator import llm
from specialists.compliance import agent, annexure, document
from specialists.compliance.prompts import system_prompt
from specialists.compliance.research import OnlineResearch
from specialists.compliance.searchworks import KycHit, read_report

log = logging.getLogger(__name__)


TOOLS_HINT = ("\n\nTools: web_search and web_extract for the web; sharepoint_search and sharepoint_read for Solar "
              "Africa's own documents (Annexure A, supplementary exclusion criteria such as the IFC list, method notes); "
              "searchworks_company_lookup to confirm a registration number.")


def _sources(log: list[dict]) -> list[dict]:
    import json

    out = []
    for call in log:
        if call["tool"] == "web_search":
            try:
                out += [{"url": r["url"], "title": r.get("title", "")} for r in json.loads(call["output"])]
            except (ValueError, TypeError, KeyError):
                continue
        elif call["tool"] == "web_extract":
            out += [{"url": u, "title": ""} for u in call["input"].get("urls", [])]
        elif call["tool"] == "sharepoint_read":
            out.append({"url": f"sharepoint:{call['input'].get('path', '')}", "title": "SharePoint"})
    return out


def _model(connectors=None, settings=None):
    if not llm.is_configured():
        return None, None, None
    sys = system_prompt()
    backend = getattr(settings, "research_backend", "tavily") if settings else "off"
    research = None
    if backend == "tavily" and connectors is not None:
        from coordinator.tools import research_tools

        def research(prompt, n):
            text, log = llm.run_tools(sys, prompt + TOOLS_HINT, research_tools(connectors, searchworks=True),
                                      max_turns=max(4, n + 2))
            return text, _sources(log)
    elif backend == "foundry" and llm.supports_research():
        def research(prompt, n):
            return llm.research(sys, prompt, n)
    return (lambda prompt, out: llm.parse(sys, prompt, out),
            lambda prompt: llm.complete(sys, prompt),
            research)


def load_annexure(connectors, settings, rules) -> annexure.Annexure:
    if settings.annexure_a_path:
        folder, name = posixpath.split(settings.annexure_a_path)
        try:
            return annexure.load(connectors.read_file(folder, name), name)
        except Exception as exc:  # noqa: BLE001  unreadable or moved: the fallback says so in the document
            log.warning("Annexure A not readable at %s: %s", settings.annexure_a_path, exc)
    return annexure.fallback(rules)


class ReportKyc:
    """SearchWorks evidence for every entity, read once per check (CK-D05).

    Order: a SearchWorks PDF the rep dropped in 04 Compliance; otherwise the SearchWorks API through the
    connectors service, saved into the folder so the evidence stays with the screening.
    """

    def __init__(self, connectors, folder: str, entities: list[agent.Entity], parse=None, fresh: bool = False) -> None:
        self._c, self._folder, self._entities, self._parse = connectors, folder, entities, parse
        self._hits: list[KycHit] | None = None
        self.sources: list[str] = []
        self.fresh = fresh  # monitoring: ask SearchWorks again instead of reusing the report in the folder

    def _load(self) -> list[KycHit]:
        reports = []
        if not self.fresh:
            names = [n for n in self._c.list_files(self._folder)
                     if n.lower().endswith((".pdf", ".json", ".txt")) and n != document.FILENAME]
            chosen = [n for n in names if "searchworks" in n.lower()] or [n for n in names if n.lower().endswith(".pdf")]
            reports = [(n, self._c.read_file(self._folder, n)) for n in chosen]
        if not reports:  # the SearchWorks API, once configured: the KYC report and the compliance screening
            for e in self._entities:
                for got in (self._c.searchworks_report(e.name, e.registration),
                            self._c.searchworks("compliance_screening", e.name, e.registration)):
                    if got:
                        self._c.upload_file(self._folder, got[0], got[1])
                        reports.append(got)
        self.sources = [n for n, _ in reports]
        return [h for name, content in reports for h in read_report(content, name, self._entities, self._parse)]

    def check(self, entity: agent.Entity) -> list[KycHit]:
        """Names compare without legal suffixes and punctuation; a hit that matches no entity (a director, a
        differently written name) is never dropped: it goes to the client so it reaches a person (review finding 7)."""
        if self._hits is None:
            self._hits = self._load()
        key = norm_name(entity.name)

        def mine(h, k):
            n = norm_name(h.entity_name)
            return not n or n == k or k in n or n in k

        out = [h for h in self._hits if mine(h, key)]
        if entity.role == "client":
            for h in self._hits:
                if not any(mine(h, norm_name(e.name)) for e in self._entities):
                    out.append(KycHit(h.entity_name, h.category, h.source, h.registration,
                                      f"{h.summary} (named in the report: {h.entity_name}; not matched to the client by name)".strip(),
                                      h.source_date))
        return out


def norm_name(name: str | None) -> str:
    s = re.sub(r"[^a-z0-9 ]", " ", (name or "").lower())
    s = re.sub(r"\b(pty|ltd|limited|proprietary|inc|incorporated|cc|npc|soc|holdings)\b", " ", s)
    return re.sub(r"\s+", " ", s).strip()


def research_activities(research_fn, entity, annex, rules, project) -> str:
    """Session 3: "we do a Google search on their company" to see whether an exclusion criterion applies."""
    from string import Template

    from specialists.compliance.prompts import load_prompt

    prompt = Template(load_prompt("activities.md")).substitute(
        entity=entity.name, registration=entity.registration or "unknown",
        context=project.description or "a solar energy project",
        criteria="\n".join(f"{c.id}. {c.text}" for c in annex.criteria))
    text, sources = research_fn(prompt, int(rules["kyc"]["online_research"].get("max_searches", 8)))
    return text + ("\nSources: " + ", ".join(s["url"] for s in sources[:10]) if sources else "")


def run_check(connectors, settings, fields: dict, folder_path: str, extra_kyc=None, filename: str | None = None,
              fresh_searchworks: bool = False) -> tuple[dict, str]:
    """Run both checks and save the document. Returns (full result, document url). Monitoring passes a dated file
    name (the screening's record and its EXCO decision stay intact) and asks SearchWorks again."""
    rules = agent.load_rules()
    parse, write, research_fn = _model(connectors, settings)
    entities = agent.entities_from_fields(fields)
    if any(e.private_individual for e in entities):
        research_fn = None  # POPIA: a private individual is not researched online (ADR-40)
    folder = f"{folder_path}/{document.FOLDER}"
    kyc = extra_kyc or ReportKyc(connectors, folder, entities, parse, fresh=fresh_searchworks)
    research = None
    if research_fn and settings.web_research_enabled and rules["kyc"]["online_research"]["enabled"]:
        research = OnlineResearch(research_fn, rules)
    annex = load_annexure(connectors, settings, rules)
    project = agent.project_from_fields(fields)
    if research_fn and settings.web_research_enabled and rules["kyc"]["online_research"].get("clarify_exclusions"):
        project.researched_activities = research_activities(research_fn, entities[0], annex, rules, project)
    result = agent.run(entities, kyc, rules, project=project, annexure=annex, research=research,
                       fields=fields, parse=parse, write=write)
    url = connectors.upload_file(folder, filename or document.FILENAME, document.build(result, fields))
    return result, url
