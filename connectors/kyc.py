"""KYC through the organisation's existing tool (ADR-07). SearchWorks: the report in the folder now,
the API when it is available (proposal, decision 06 of session 3)."""
from specialists.compliance.agent import Entity, KycHit


class SearchWorksReportProvider:
    def __init__(self, parsed_hits: list[dict] | None = None) -> None:
        self._hits = parsed_hits or []

    def check(self, entity: Entity) -> list[KycHit]:
        return [KycHit(**h) for h in self._hits if h["entity_name"].lower() == entity.name.lower()]
