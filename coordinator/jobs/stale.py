"""R-010: a screening that has waited too long, or whose due date is close, is raised on the item, to the people
who may answer and the environmental rep. Waiting time comes from the last checkpoint."""
from datetime import UTC, datetime, timedelta


def run(graph, connectors, settings, now: datetime | None = None) -> dict:
    now = now or datetime.now(UTC)
    raised = []
    for item in connectors.list_items():
        item_id = str(item["id"])
        snap = graph.get_state({"configurable": {"thread_id": item_id}})
        if not snap.values or not snap.next:
            continue  # not started, or finished
        reasons = []
        wait = next((i.value for t in snap.tasks for i in t.interrupts), None)
        since = datetime.fromisoformat(snap.created_at) if getattr(snap, "created_at", None) else None
        if wait and since and now - since > timedelta(days=settings.stale_after_days):
            reasons.append(f"it has waited {(now - since).days} days for {wait['type'].replace('_', ' ')}")
        due = item["fields"].get("due_date")
        try:
            due_at = datetime.fromisoformat(due).replace(tzinfo=UTC) if due else None
        except ValueError:
            due_at = None
        if due_at and due_at - now < timedelta(days=settings.due_soon_days):
            reasons.append(f"the due date is {due_at:%Y-%m-%d}")
        if not reasons:
            continue
        who = list(dict.fromkeys([*(wait or {}).get("allowed", []), item["fields"].get("env_rep", "")]))
        connectors.comment(item_id, f"This screening needs attention: {' and '.join(reasons)}.",
                           mention_user_ids=[w for w in who if w])
        raised.append(item_id)
    return {"raised": raised}
