"""Fallback for Slack events (session 3: "check every 10 minutes"): read the thread of every flagged item that
is waiting for EXCO and resume on the newest decision. Runs as a Container Apps job; harmless next to events,
because a screening that already resumed is no longer waiting. One broken thread never stops the others."""
import logging

log = logging.getLogger(__name__)


def run(graph, connectors, waiting_for, exco_value, resume, flagged_lane: str) -> dict:
    checked, resumed, failed = 0, [], []
    for item in connectors.list_items():
        item_id = str(item["id"])
        if waiting_for(item_id) != "xco_decision":
            continue
        slack = (graph.get_state({"configurable": {"thread_id": item_id}}).values.get("compliance") or {}).get("slack")
        if not slack:
            continue
        checked += 1
        try:
            for msg in reversed(connectors.slack_replies(slack["ts"])[1:]):  # newest first, skip the flag itself
                if msg.get("bot_id"):
                    continue
                value = exco_value(msg.get("user", ""), msg.get("text", ""), msg.get("ts", ""))
                if value:
                    resume(item_id, value)
                    resumed.append(item_id)
                    break
        except Exception as exc:  # noqa: BLE001
            log.warning("exco poll failed for %s: %s", item_id, exc)
            failed.append(item_id)
    return {"checked": checked, "resumed": resumed, "failed": failed, "lane": flagged_lane}
