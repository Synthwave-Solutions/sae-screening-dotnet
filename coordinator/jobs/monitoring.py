"""Monitoring (CK-D13, CK-D14): re-check only the clients the team flagged for monitoring, while the proposal is
live. A new flag is raised the same way as in the screening: Monday note, Rethabile tagged, EXCO channel.
The schedule is the job's cron (rules.yaml monitoring.interval_days, [confirm])."""
import logging
from datetime import UTC, datetime

from specialists.compliance import agent, document
from specialists.compliance.privacy import redact
from specialists.compliance.service import run_check

log = logging.getLogger(__name__)


def run(connectors, settings, status=None, remember=None) -> dict:
    """status(item_id) -> (active, last_issue); remember(item_id, issue). A screening in progress is skipped (it
    has its own check), the screening's record stays intact (a dated document), SearchWorks is asked again, and an
    issue identical to the last one (for example the one EXCO already decided) is not raised again."""
    from coordinator.clients.connectors import signed

    connectors = signed(connectors)
    rules = agent.load_rules()
    checked, flagged = [], []
    for item in connectors.list_items():
        fields = item["fields"]
        if not agent.monitoring_wanted(fields, rules).enabled:
            continue
        active, last_issue = status(str(item["id"])) if status else (False, None)
        if active:
            continue
        path, _ = connectors.create_screening_folder(fields.get("site_name", ""), fields.get("site_id", ""))
        result, url = run_check(connectors, settings, fields, path,
                                filename=f"Compliance and KYC check (monitoring {datetime.now(UTC):%Y-%m-%d}).docx",
                                fresh_searchworks=True)
        checked.append(item["id"])
        issue = agent.public_summary(result)["issue"]
        if result["status"] != "flag" or issue == last_issue:
            continue
        if remember:
            remember(str(item["id"]), issue)
        flagged.append(item["id"])
        summary = agent.public_summary(result) | {"doc_url": url}
        connectors.comment(item["id"], redact(f"Monitoring {datetime.now(UTC):%Y-%m-%d}: new compliance concern. "
                                              f"{summary['issue']}\nDocument: {url}"),
                           mention_user_ids=[u for u in (settings.xco_escalation_user_id,) if u])
        try:
            connectors.slack_post_flag("*Monitoring*\n" + document.exco_message(fields, summary, url), item["id"])
        except Exception as exc:  # noqa: BLE001  Monday carries the alert if Slack is down
            log.warning("slack post failed for %s: %s", item["id"], exc)
    return {"checked": checked, "flagged": flagged}
