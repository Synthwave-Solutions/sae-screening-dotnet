"""Turn a Monday comment or a Slack reply into a resume value for whatever the graph is waiting on.

Deliberately simple keyword rules: predictable, testable, and visible to the team.
EXCO decision (CK-D10): any sign of an okay is enough; a clear no closes; anything else (a question, a remark)
does not resume the run. The 'XCO: exception' wording from session 2 still works.
"""
import re

_NO = re.compile(
    r"(xco\s*:\s*not\s+compliant|\bnot\s+compliant\b|\bnon[- ]compliant\b|\bdo\s+not\s+proceed\b|\bdon'?t\s+proceed\b|"
    r"^\s*no\b|\bnot\s+ok(ay)?\b|\bnot\s+happy\b|\bdeclined?\b|\breject(ed)?\b|\bno[- ]go\b|\bexclude\s+it\b|\bcannot\s+proceed\b|"
    r"\bcan'?t\s+proceed\b|\bnot\s+approved\b|:-1:|\U0001f44e)", re.IGNORECASE)
_OK = re.compile(
    r"(xco\s*:\s*exception|\bapproved?\b|\bgo\s+ahead\b|\bgo-ahead\b|\bproceed\b|\bhappy\s+to\b|\bok(ay)?\b|"
    r"\bfine\b|\byes\b|\bagreed?\b|\bexception\s+(granted|approved)\b|\bcontinue\b|:\+1:|:thumbsup:|"
    r":white_check_mark:|\U0001f44d|✅)", re.IGNORECASE)


def parse_exco(text: str) -> str | None:
    t = (text or "").strip()
    if not t:
        return None
    if _NO.search(t):
        return "not_compliant"
    if t.endswith("?") and not re.search(r"\b(approved?|go ahead|proceed)\b", t, re.IGNORECASE):
        return None  # a question back to the team is not a decision
    if _OK.search(t):
        return "exception"
    return None


def parse(waiting_for: str, text: str) -> dict | None:
    t = text.strip().lower()
    if waiting_for == "plan_approval":
        if re.search(r"\b(approved?|go ahead|go-ahead)\b", t):
            return {"approved": True}
        return {"approved": False, "feedback": text.strip()}
    if waiting_for == "xco_decision":
        decision = parse_exco(text)
        return {"decision": decision, "grounds": text.strip(), "channel": "monday"} if decision else None
    if waiting_for == "missing_info":
        if re.search(r"\b(updated|added|done)\b", t):
            return {"fields": {}}  # fields are re-read from the item by intake_check
        return None
    return None
