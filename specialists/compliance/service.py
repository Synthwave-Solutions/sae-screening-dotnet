"""Wires the Compliance & KYC agent to the outside world: SharePoint (Annexure A, the SearchWorks report, the
check document), the model (reading, research, reasons) and the settings. Used by the Coordinator node and by
the monitoring job, so both run exactly the same check.
"""
import logging
import posixpath

from coordinator import llm
from specialists.compliance import agent, annexure, document
from specialists.compliance.prompts import system_prompt
from specialists.compliance.research import OnlineResearch
from specialists.compliance.searchworks import KycHit, read_report

log = logging.getLogger(__name__)


def _model():
    if not llm.is_configured():
        return None, None, None
    sys = system_prompt()
    return (lambda prompt, out: llm.parse(sys, prompt, out),
            lambda prompt: llm.complete(sys, prompt),
            lambda prompt, n: llm.research(sys, prompt, n))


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

    def __init__(self, connectors, folder: str, entities: list[agent.Entity], parse=None) -> None:
        self._c, self._folder, self._entities, self._parse = connectors, folder, entities, parse
        self._hits: list[KycHit] | None = None
        self.sources: list[str] = []

    def _load(self) -> list[KycHit]:
        names = [n for n in self._c.list_files(self._folder) if n.lower().endswith(".pdf")]
        reports = [(n, self._c.read_file(self._folder, n)) for n in names if "searchworks" in n.lower()] or \
                  [(n, self._c.read_file(self._folder, n)) for n in names]
        if not reports:
            for e in self._entities:
                got = self._c.searchworks_report(e.name, e.registration)
                if got:
                    self._c.upload_file(self._folder, got[0], got[1])
                    reports.append(got)
        self.sources = [n for n, _ in reports]
        return [h for name, content in reports for h in read_report(content, name, self._entities, self._parse)]

    def check(self, entity: agent.Entity) -> list[KycHit]:
        if self._hits is None:
            self._hits = self._load()
        key = entity.name.strip().lower()
        return [h for h in self._hits if h.entity_name.strip().lower() in (key, "") or key in h.entity_name.lower()]


def run_check(connectors, settings, fields: dict, folder_path: str, extra_kyc=None) -> tuple[dict, str]:
    """Run both checks and save the document. Returns (full result, document url)."""
    rules = agent.load_rules()
    parse, write, research_fn = _model()
    entities = agent.entities_from_fields(fields)
    folder = f"{folder_path}/{document.FOLDER}"
    kyc = extra_kyc or ReportKyc(connectors, folder, entities, parse)
    research = None
    if research_fn and settings.web_research_enabled and rules["kyc"]["online_research"]["enabled"]:
        research = OnlineResearch(research_fn, rules)
    result = agent.run(entities, kyc, rules, project=agent.project_from_fields(fields),
                       annexure=load_annexure(connectors, settings, rules), research=research,
                       fields=fields, parse=parse, write=write)
    url = connectors.upload_file(folder, document.FILENAME, document.build(result, fields))
    return result, url
