"""Compliance & KYC specialist: deterministic rules first, so every verdict is explainable.

The model is not needed to decide a match; it can help later with fuzzy entity resolution, behind these rules.
"""
import re
from dataclasses import asdict, dataclass
from pathlib import Path
from typing import Protocol

import yaml

RULES_PATH = Path(__file__).with_name("rules.yaml")


@dataclass
class Entity:
    role: str  # client | parent
    name: str
    registration: str | None = None
    activity: str = ""  # what the company does, from the request form


@dataclass
class KycHit:
    entity_name: str
    category: str  # sanctions | embargoes | environmental | social | legal
    source: str  # tool report reference
    registration: str | None = None


@dataclass
class Finding:
    kind: str  # exclusion | kyc
    severity: str  # flag | note
    entity: str
    detail: str
    source: str


class KycProvider(Protocol):
    def check(self, entity: Entity) -> list[KycHit]: ...


class NoKycHits:
    def check(self, entity: Entity) -> list[KycHit]:
        return []


def load_rules(path: Path = RULES_PATH) -> dict:
    return yaml.safe_load(path.read_text())


def _matches(text: str, term: str) -> bool:
    return re.search(rf"\b{re.escape(term.lower())}\b", text.lower()) is not None


def exclusion_check(entities: list[Entity], rules: dict) -> list[Finding]:
    findings = []
    for lst in rules["exclusion_lists"]:
        for cat in lst["categories"]:
            for entity in entities:
                if entity.role not in rules["apply_to"]:
                    continue
                for term in [cat["category"], *cat.get("sub_categories", [])]:
                    if _matches(f"{entity.name} {entity.activity}", term):
                        findings.append(Finding(
                            kind="exclusion", severity="flag", entity=entity.name,
                            detail=f"matches '{term}' under '{cat['category']}'",
                            source=f"{lst['name']} (version {lst['version']})",
                        ))
                        break
    return findings


def kyc_check(entities: list[Entity], rules: dict, provider: KycProvider) -> list[Finding]:
    findings = []
    flag_categories = set(rules["kyc"]["flag_categories"])
    for entity in entities:
        if entity.role not in rules["apply_to"]:
            continue
        for hit in provider.check(entity):
            if hit.category not in flag_categories:
                continue
            confirmed = (
                not rules["kyc"]["require_identifier_match"]
                or (hit.registration and entity.registration and hit.registration == entity.registration)
            )
            findings.append(Finding(
                kind="kyc", severity="flag" if confirmed else "note", entity=entity.name,
                detail=f"{hit.category} hit" + ("" if confirmed else ", name match without a matching registration number"),
                source=hit.source,
            ))
    return findings


def run(entities: list[Entity], provider: KycProvider | None = None, rules: dict | None = None) -> dict:
    rules = rules or load_rules()
    findings = exclusion_check(entities, rules) + kyc_check(entities, rules, provider or NoKycHits())
    status = "flag" if any(f.severity == "flag" and f.kind in rules["hard_stop_on"] for f in findings) else "clear"
    return {
        "status": status,
        "findings": [asdict(f) for f in findings],
        "list_versions": {lst["name"]: lst["version"] for lst in rules["exclusion_lists"]},
        "rules_version": rules["version"],
    }


def entities_from_fields(fields: dict) -> list[Entity]:
    out = [Entity("client", fields.get("company_name", ""), fields.get("company_registration"), fields.get("activity", ""))]
    if fields.get("parent_company"):
        out.append(Entity("parent", fields["parent_company"], fields.get("parent_registration"), fields.get("activity", "")))
    return out
