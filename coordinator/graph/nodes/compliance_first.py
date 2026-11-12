"""Compliance & KYC (session 3). HITL gate 2: a flag is a hard stop until EXCO decides.

Flow (design board, CK-D01 to CK-D18):
- `compliance_first`: both checks, the check document in 04 Compliance, a note with the link on Monday.
  On a flag: the flagged lane, Rethabile tagged on Monday, and a message with the document in the EXCO Slack
  channel. All side effects sit here, before the wait, because an interrupted node re-runs from the top.
- `xco_decision`: only the wait. Resumed by a reply in the Slack thread, a Monday comment or the polling job.
- `record_decision`: logs who decided, when and the grounds on Monday, in the document and in the thread.
- `close_not_compliant`: the item goes to Finished (not compliant).
KYC details never enter the graph state (CK-D16): the state holds the verdict, counts and the document link.
"""
import logging

from langgraph.types import interrupt

from coordinator.graph import lanes
from coordinator.graph.deps import Deps
from specialists.compliance import agent as compliance
from specialists.compliance import document
from specialists.compliance.privacy import redact
from specialists.compliance.service import run_check

log = logging.getLogger(__name__)


def compliance_first(state: dict, deps: Deps) -> dict:
    sid, fields, c = state["screening_id"], state["fields"], deps.connectors
    c.move_to_lane(sid, lanes.COMPLIANCE)
    result, url = run_check(c, deps.settings, fields, state["folder_path"], extra_kyc=deps.kyc)
    summary = compliance.public_summary(result) | {"doc_url": url}
    c.set_link(sid, "compliance_check", url, "Compliance and KYC check")

    if result["status"] == "clear":
        c.comment(sid, f"Compliance and KYC check done: CLEAR. Document: {url}")
        return {"compliance": summary, "events": ["compliance_first: clear"]}

    c.move_to_lane(sid, lanes.FLAGGED)
    c.comment(
        sid,
        redact(f"Compliance and KYC check done: FLAG. {summary['issue']}\nDocument: {url}\n"
               "Raised in the EXCO Slack channel. EXCO decides there; an okay continues the screening as an exception."),
        mention_user_ids=[u for u in (deps.settings.xco_escalation_user_id,) if u],
    )
    slack = None
    try:
        slack = c.slack_post_flag(document.exco_message(fields, summary, url), sid)
        c.slack_upload(slack["ts"], document.FILENAME, c.read_file(f"{state['folder_path']}/{document.FOLDER}",
                                                                    document.FILENAME))
    except Exception as exc:  # noqa: BLE001  Slack down or not set up: Monday still carries the flag
        c.comment(sid, f"Could not post in the EXCO Slack channel ({type(exc).__name__}). "
                       "Reply here instead: an okay continues, 'not compliant' closes.",
                  mention_user_ids=[u for u in (deps.settings.xco_escalation_user_id,) if u])
    return {"compliance": summary | {"slack": slack}, "events": ["compliance_first: flag"]}


def xco_decision(state: dict, deps: Deps) -> dict:
    """Resume value: {"decision": "exception" | "not_compliant", "by", "at", "grounds", "channel", "permalink"}."""
    value = interrupt({"type": "xco_decision", "slack": state["compliance"].get("slack"),
                       "doc_url": state["compliance"].get("doc_url"),
                       "allowed": deps.settings.monday_exco_approvers})  # a Monday decision only from the named approvers
    if value.get("decision") not in ("exception", "not_compliant"):
        raise ValueError(f"unknown EXCO decision: {value.get('decision')!r}")
    return {"xco_decision": value["decision"], "xco_detail": value, "events": [f"xco_decision: {value['decision']}"]}


def record_decision(state: dict, deps: Deps) -> dict:
    """CK-D10: the decision, who, when and the grounds, logged on Monday, in the document and in the thread."""
    d, c, sid = state["xco_detail"], deps.connectors, state["screening_id"]
    label = "exception granted" if d["decision"] == "exception" else "not compliant"
    line = (f"EXCO decision: {label}, by {d.get('by') or 'EXCO'} on {d.get('at') or 'today'} "
            f"(via {d.get('channel', 'monday')}). Grounds: {d.get('grounds') or 'none given'}.")
    c.comment(sid, redact(line))
    folder = f"{state['folder_path']}/{document.FOLDER}"
    try:
        c.upload_file(folder, document.FILENAME, document.add_decision(c.read_file(folder, document.FILENAME), d))
    except Exception:  # noqa: BLE001  the Monday log above is the record of truth if the document is locked
        c.comment(sid, "Note: the check document could not be updated with the decision; it is logged here.")
    slack = state["compliance"].get("slack")
    if slack:
        nxt = "The screening continues." if d["decision"] == "exception" else "The item is closed."
        try:
            c.slack_reply(slack["ts"], redact(f"Logged: {label}. {nxt}"))
        except Exception as exc:  # noqa: BLE001  the Monday log is the record; the thread reply is a courtesy
            log.warning("slack reply failed for %s: %s", sid, exc)
    return {"events": [f"record_decision: {d['decision']}"]}


def close_not_compliant(state: dict, deps: Deps) -> dict:
    deps.connectors.move_to_lane(state["screening_id"], lanes.FINISHED_NOT_COMPLIANT)
    deps.connectors.comment(state["screening_id"], "Closed: not compliant, by EXCO decision.")
    return {"outcome": "not_compliant", "events": ["closed: not compliant"]}
