"""A later alert from SearchWorks on a client already screened (session 3: DocFox did this; does SearchWorks?).
Payload is ours to agree with SearchWorks: {"registration", "category", "summary", "source"}. [confirm]"""
import logging

from specialists.compliance.privacy import redact

log = logging.getLogger(__name__)


def handle(connectors, settings, payload: dict) -> dict:
    reg = str(payload.get("registration", "")).replace(" ", "")
    items = [i for i in connectors.list_items()
             if str(i["fields"].get("company_registration", "")).replace(" ", "") == reg and reg]
    for item in items:
        text = redact(f"SearchWorks alert ({payload.get('category', 'kyc')}): {payload.get('summary', '')} "
                      f"Source: {payload.get('source', 'SearchWorks')}")
        connectors.comment(item["id"], text, mention_user_ids=[u for u in (settings.xco_escalation_user_id,) if u])
        try:
            connectors.slack_post_flag(f"*SearchWorks alert* for {item['fields'].get('company_name', '')}\n{text}",
                                       item["id"])
        except Exception as exc:  # noqa: BLE001
            log.warning("slack post failed for %s: %s", item["id"], exc)
    return {"matched": [i["id"] for i in items]}
