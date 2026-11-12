"""Compliance & KYC agent (session 3, 10 November 2026).

Two separate checks (CK-D01): the exclusion check against Annexure A, and the KYC check on the client and
its parent company. Deterministic rules decide CLEAR or FLAG, so every verdict is explainable; the model reads
documents, researches online and writes the reasons, behind those rules. Without a model configured the agent
still runs (keyword matching and templated reasons), which is how the tests and the local demo run.
"""
import re
from collections.abc import Callable
from dataclasses import asdict, dataclass, field
from datetime import UTC, datetime
from pathlib import Path
from string import Template
from typing import Protocol

import yaml
from pydantic import BaseModel

from specialists.compliance import annexure as annexure_mod
from specialists.compliance.annexure import Annexure
from specialists.compliance.prompts import load_prompt
from specialists.compliance.searchworks import KycHit

RULES_PATH = Path(__file__).with_name("rules.yaml")


@dataclass
class Entity:
    role: str  # client | parent
    name: str
    registration: str | None = None
    activity: str = ""  # what the company does, from the request form
    private_individual: bool = False


@dataclass
class Project:
    site_name: str = ""
    site_id: str = ""
    description: str = ""
    project_type: str = ""
    location: str = ""
    screening_type: str = ""
    contract_type: str = ""
    funder: str = ""
    researched_activities: str = ""  # what online research found the company does (for the exclusion check)

    def as_text(self, include_research: bool = True) -> str:
        """Researched activities are for the model only: online research never raises a flag by keyword (ADR-47)."""
        return "\n".join(f"{k.replace('_', ' ')}: {v}" for k, v in asdict(self).items()
                         if v and (include_research or k != "researched_activities"))


@dataclass
class Finding:
    kind: str  # exclusion | kyc
    severity: str  # flag | note
    entity: str
    detail: str
    source: str
    category: str = ""
    source_date: str = ""
    criterion_id: str = ""


class KycProvider(Protocol):
    def check(self, entity: Entity) -> list[KycHit]: ...


class NoKycHits:
    def check(self, entity: Entity) -> list[KycHit]:
        return []


# ---- the model's structured answers -------------------------------------------------------------------
class _ExclusionHit(BaseModel):
    criterion_id: str
    applies: bool
    reason: str
    evidence: str
    to_confirm: str


class _ExclusionAssessment(BaseModel):
    hits: list[_ExclusionHit]


Parse = Callable[[str, type[BaseModel]], BaseModel]  # (prompt, output type) -> object, system prompt bound
Write = Callable[[str], str]  # (prompt) -> text, system prompt bound


def load_rules(path: Path = RULES_PATH) -> dict:
    return yaml.safe_load(path.read_text())


def _matches(text: str, term: str) -> bool:
    return re.search(rf"\b{re.escape(term.lower())}\b", text.lower()) is not None


def contract_key(value: str, rules: dict) -> str:
    v = (value or "").strip().lower()
    for key in ("ppa", "outright_purchase"):
        if any(v == label.lower() or label.lower() in v for label in rules["contract_type"][key]["labels"]):
            return key
    return "unknown"


# ---- check 1: exclusions -------------------------------------------------------------------------------
def exclusion_check(entities: list[Entity], rules: dict, annexure: Annexure | None = None,
                    project: Project | None = None, parse: Parse | None = None) -> list[Finding]:
    annexure = annexure or annexure_mod.fallback(rules)
    source = f"{annexure.name} (version {annexure.version})"
    project_text = project.as_text() if project else ""
    request_text = project.as_text(include_research=False) if project else ""
    findings: list[Finding] = []
    seen: set[tuple[str, str]] = set()

    for crit in annexure.criteria:  # deterministic: keywords the list owner wrote into the criterion
        for entity in entities:
            if entity.role not in rules["apply_to"]:
                continue
            haystack = f"{entity.name} {entity.activity} {request_text}"
            for term in crit.keywords:
                if _matches(haystack, term):
                    findings.append(Finding("exclusion", "flag", entity.name,
                                            f"matches '{term}' under criterion {crit.id}: {crit.text}",
                                            source, "exclusion", criterion_id=crit.id))
                    seen.add((crit.id, entity.name))
                    break

    if parse is not None and annexure.criteria:  # the model judges criteria that have no keywords
        prompt = Template(load_prompt("exclusion.md")).substitute(
            project=project_text or "(no project description)",
            entities="\n".join(f"- {e.role}: {e.name}. Activity: {e.activity or 'not stated'}" for e in entities),
            version=annexure.version,
            criteria="\n".join(f"{c.id}. {c.text}" for c in annexure.criteria))
        out = parse(prompt, _ExclusionAssessment)
        known = {c.id: c for c in annexure.criteria}
        client = next((e.name for e in entities if e.role == "client"), "project")
        for hit in out.hits:
            crit = known.get(hit.criterion_id)
            if crit is None or (crit.id, client) in seen:
                continue
            if hit.applies:
                findings.append(Finding("exclusion", "flag", client,
                                        f"criterion {crit.id}: {crit.text}. {hit.reason} Evidence: {hit.evidence}",
                                        source, "exclusion", criterion_id=crit.id))
            elif hit.to_confirm:
                findings.append(Finding("exclusion", "note", client,
                                        f"criterion {crit.id}: {crit.text}. To confirm: {hit.to_confirm}",
                                        source, "exclusion", criterion_id=crit.id))
    return findings


# ---- check 2: know your customer ---------------------------------------------------------------------
def kyc_needed(fields: dict, rules: dict) -> tuple[bool, str]:
    for rule in rules["kyc"].get("skip_when") or []:
        if rule == "existing_customer_recent_kyc" and str(fields.get("recent_kyc", "")).lower() in ("yes", "true"):
            return False, "existing customer with a recent KYC check (rule existing_customer_recent_kyc)"
    return True, ""


def norm_registration(value: str | None) -> str:
    """Registration numbers compared by their number groups: "K2020/000001/07", "2020-000001-07" and
    "2020/000001/7" are the same company."""
    return "/".join(g.lstrip("0") or "0" for g in re.findall(r"\d+", value or ""))


def _is_url(source: str) -> bool:
    return source.startswith(("http://", "https://"))


def kyc_check(entities: list[Entity], rules: dict, providers: list[KycProvider],
              contract: str = "unknown") -> list[Finding]:
    categories = set(rules["kyc"]["categories"])
    flag_cats = set(rules["contract_type"][contract]["flag_categories"]) | set(rules["kyc"]["always_flag"])
    findings: list[Finding] = []
    for entity in entities:
        if entity.role not in rules["apply_to"]:
            continue
        for provider in providers:
            for hit in provider.check(entity):
                if hit.category not in categories:
                    continue
                if _is_url(hit.source):  # online research: supplementary, a note unless the rules allow flags
                    confirmed = not hit.summary.startswith("[unconfirmed]")
                    why = "" if confirmed else ", possibly another company"
                    if confirmed and not rules["kyc"]["online_research"].get("can_flag", False):
                        findings.append(Finding("kyc", "note", entity.name,
                                                f"{hit.category}: {hit.summary} (online research, supplementary to "
                                                "SearchWorks)", hit.source, hit.category, hit.source_date))
                        continue
                else:  # report: a different number means another company; a missing one fails closed (ADR-64)
                    hit_reg, own_reg = norm_registration(hit.registration), norm_registration(entity.registration)
                    unknown = not hit_reg or not own_reg
                    always = hit.category in rules["kyc"]["always_flag"]
                    required = rules["kyc"]["require_identifier_match"]
                    confirmed = not required or hit_reg == own_reg or (unknown and always)
                    if confirmed:
                        why = ", registration number not in the report: to confirm" if unknown and required else ""
                    else:
                        why = (", name match without a registration number" if unknown
                               else ", name match with a different registration number")
                weighs = hit.category in flag_cats
                severity = "flag" if confirmed and weighs else "note"
                if confirmed and not weighs:
                    why = f", a note under contract type {contract.replace('_', ' ')}"
                detail = f"{hit.category}" + (f": {hit.summary}" if hit.summary else " hit") + why
                findings.append(Finding("kyc", severity, entity.name, detail, hit.source, hit.category,
                                        hit.source_date))
    return findings


# ---- the verdict -----------------------------------------------------------------------------------------
def _issue(findings: list[Finding]) -> str:
    flags = [f for f in findings if f.severity == "flag"]
    if not flags:
        return ""
    # ADR-41: categories and counts only; the KYC details stay in the check document
    parts = []
    exclusions = list(dict.fromkeys(f.criterion_id for f in flags if f.kind == "exclusion"))
    if exclusions:
        parts.append(f"exclusion: Annexure A criterion {', '.join(exclusions)}")
    kyc: dict[str, int] = {}
    for f in flags:
        if f.kind == "kyc":
            kyc[f.category] = kyc.get(f.category, 0) + 1
    if kyc:
        parts.append("KYC: " + ", ".join(f"{k} ({v})" for k, v in kyc.items()))
    return f"{len(flags)} flag(s), {'; '.join(parts)}. Details in the check document."


def _template_reasons(status: str, findings: list[Finding], annexure: Annexure, kyc_ran: bool,
                      kyc_reason: str, contract: str) -> str:
    checks = f"Exclusion check against {annexure.name} (version {annexure.version})" + (
        "; KYC check (SearchWorks report and online research)" if kyc_ran else f"; KYC skipped: {kyc_reason}")
    if status == "clear":
        notes = [f for f in findings if f.severity == "note"]
        return (f"CLEAR. {checks}. No Annexure A criterion applies and no KYC finding weighs as a flag under "
                f"contract type {contract.replace('_', ' ')}."
                + (f" {len(notes)} note(s) for the representative to read." if notes else ""))
    lines = [f"FLAG. {checks}."]
    for f in findings:
        if f.severity == "flag":
            lines.append(f"- {f.kind.upper()} {f.entity}: {f.detail} (source: {f.source})")
    return "\n".join(lines)


def run(entities: list[Entity], provider: KycProvider | None = None, rules: dict | None = None, *,
        project: Project | None = None, annexure: Annexure | None = None, research: KycProvider | None = None,
        fields: dict | None = None, parse: Parse | None = None, write: Write | None = None) -> dict:
    rules = rules or load_rules()
    annexure = annexure or annexure_mod.fallback(rules)
    project = project or Project()
    contract = contract_key(project.contract_type, rules)

    findings = exclusion_check(entities, rules, annexure, project, parse)
    kyc_ran, kyc_reason = kyc_needed(fields or {}, rules)
    providers = [p for p in (provider or NoKycHits(), research) if p is not None]
    if kyc_ran:
        findings += kyc_check(entities, rules, providers, contract)

    status = "flag" if any(f.severity == "flag" and f.kind in rules["hard_stop_on"] for f in findings) else "clear"
    if write is not None:
        reasons = write(Template(load_prompt("verdict.md")).substitute(
            status=status.upper(), contract_type=contract.replace("_", " "),
            checks="exclusion" + (", KYC" if kyc_ran else f" (KYC skipped: {kyc_reason})"),
            version=annexure.version,
            findings="\n".join(f"- [{f.severity}] {f.kind} {f.entity}: {f.detail} (source: {f.source})"
                               for f in findings) or "(none)"))
    else:
        reasons = _template_reasons(status, findings, annexure, kyc_ran, kyc_reason, contract)

    return {
        "status": status,
        "reasons": reasons,
        "issue": _issue(findings),
        "findings": [asdict(f) for f in findings],
        "annexure": {"name": annexure.name, "version": annexure.version, "is_fallback": annexure.is_fallback,
                     "criteria": len(annexure.criteria)},
        "list_versions": {annexure.name: annexure.version},
        "kyc": {"ran": kyc_ran, "skipped_reason": kyc_reason},
        "contract_type": contract,
        "rules_version": rules["version"],
        "checked_at": datetime.now(UTC).isoformat(timespec="seconds"),
    }


def public_summary(result: dict) -> dict:
    """What leaves the agent (CK-D16): the verdict and counts, never the KYC details themselves."""
    from specialists.compliance.privacy import redact

    flags = [f for f in result["findings"] if f["severity"] == "flag"]
    return {
        "status": result["status"],
        "issue": redact(result["issue"]),
        "flags": len(flags),
        "notes": len(result["findings"]) - len(flags),
        "flag_kinds": sorted({f["kind"] for f in flags}),
        "list_versions": result["list_versions"],
        "rules_version": result["rules_version"],
        "contract_type": result["contract_type"],
        "kyc_ran": result["kyc"]["ran"],
        "checked_at": result["checked_at"],
    }


# ---- inputs from the Monday item -----------------------------------------------------------------------
def _yes(v) -> bool:
    return str(v or "").strip().lower() in ("yes", "true", "y", "1")


def entities_from_fields(fields: dict) -> list[Entity]:
    private = _yes(fields.get("private_individual"))
    out = [Entity("client", fields.get("company_name", ""), fields.get("company_registration"),
                  fields.get("activity", ""), private)]
    parent = (fields.get("parent_company") or "").strip()
    if parent and parent.lower() not in ("none", "n/a", "-"):
        out.append(Entity("parent", parent, fields.get("parent_registration"), fields.get("activity", "")))
    return out


def project_from_fields(fields: dict) -> Project:
    return Project(
        site_name=fields.get("site_name", ""), site_id=fields.get("site_id", ""),
        description=fields.get("project_description", ""), project_type=fields.get("project_type", ""),
        location=fields.get("location", ""), screening_type=fields.get("screening_type", ""),
        contract_type=fields.get("contract_type", ""), funder=fields.get("funder", ""),
    )


@dataclass
class Monitoring:
    enabled: bool
    reason: str = ""
    extra: dict = field(default_factory=dict)


def monitoring_wanted(fields: dict, rules: dict) -> Monitoring:
    cfg = rules["monitoring"]
    if str(fields.get(cfg["proposal_field"], "")).strip().lower() in cfg["stop_on"]:
        return Monitoring(False, "proposal lost")
    if not _yes(fields.get(cfg["field"])):
        return Monitoring(False, "monitoring not requested on the item")
    return Monitoring(True)
