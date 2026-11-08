"""Turn a Monday comment into a resume value for whatever the graph is waiting on.

Deliberately simple keyword rules: predictable, testable, and visible to the team. [confirm wording with Gabby]
"""
import re


def parse(waiting_for: str, text: str) -> dict | None:
    t = text.strip().lower()
    if waiting_for == "plan_approval":
        if re.search(r"\b(approved?|go ahead|go-ahead)\b", t):
            return {"approved": True}
        return {"approved": False, "feedback": text.strip()}
    if waiting_for == "xco_decision":
        if re.search(r"xco\s*:\s*exception", t):
            return {"decision": "exception"}
        if re.search(r"xco\s*:\s*not\s+compliant", t):
            return {"decision": "not_compliant"}
        return None  # other chatter on the item does not resume the run
    if waiting_for == "missing_info":
        if re.search(r"\b(updated|added|done)\b", t):
            return {"fields": {}}  # fields are re-read from the item by intake_check
        return None
    return None
