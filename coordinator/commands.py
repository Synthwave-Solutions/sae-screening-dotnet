"""Turn a Monday comment or a Slack reply into a resume value for whatever the graph is waiting on.

Simple rules: predictable, testable, visible to the team. Negation is handled ("I would not approve this" is a no),
a question or a hold ("let me check first") is not a decision, and the agent's own comments are never answers
(they start with AGENT_MARKER). EXCO (ADR-35): any clear okay is an exception; a clear no closes; anything else
keeps the screening waiting. Same rules as the C# version (Commands.cs).
"""
import re

AGENT_MARKER = "[Screening agent]"


def sign(body: str) -> str:
    """Every comment the agent posts carries the marker, so a webhook for it is never read as a person's answer."""
    return body if body.startswith(AGENT_MARKER) else f"{AGENT_MARKER} {body}"


def is_agent(body: str | None) -> bool:
    return (body or "").lstrip().startswith(AGENT_MARKER)


_NEG = r"(?:not|never|don'?t|do\s+not|shouldn'?t|should\s+not|won'?t|will\s+not|wouldn'?t|would\s+not|cannot|can'?t|no\s+longer)"
_YES = r"(?:approve[sd]?|proceed|ok(?:ay)?|fine|go\s*-?\s*ahead|continue|happy|agree[sd]?|accept(?:ed)?|compliant)"

_POSITIVE_NEGATIVES = re.compile(
    r"\bno\s+(?:problem|problems|objection|objections|issue|issues|concern|concerns|worries)\b|\bnot\s+a\s+no[\s-]*go\b"
    r"|\bno\s+reason\s+not\s+to\b", re.IGNORECASE)
_NEGATED_YES = re.compile(r"\b" + _NEG + r"\b(?:\W+\w+){0,3}?\W+" + _YES + r"\b", re.IGNORECASE)
_EXPLICIT_NO = re.compile(
    r"\b(?:not\s+compliant|non[\s-]*compliant|no[\s-]*go|reject(?:ed)?|declined?|exclude\s+it|issue\s+stands|refuse[sd]?)\b"
    "|:-1:|:thumbsdown:|\U0001f44e", re.IGNORECASE)
_BARE_NO = re.compile(r"^\W*(?:no|nope|nee)\W*$|^\W*no\W*[,.;!]", re.IGNORECASE)
_HOLD = re.compile(
    r"\b(?:hold\s+on|wait|let\s+me\s+check|checking|check\s+with|will\s+revert|get\s+back|not\s+yet|before\s+we\s+decide"
    r"|first\s+discuss|tbc|to\s+be\s+confirmed)\b", re.IGNORECASE)
_OK = re.compile(r"xco\s*:\s*exception|\b" + _YES + r"\b|:\+1:|:thumbsup:|:white_check_mark:|\U0001f44d|✅|\byes\b", re.IGNORECASE)
_XCO_NO = re.compile(r"xco\s*:\s*not\s+compliant", re.IGNORECASE)
_UPDATED = re.compile(r"\b(?:updated|added|done|uploaded|completed|filled)\b", re.IGNORECASE)
_APPROVE = re.compile(r"\b(?:approved?|go\s*-?\s*ahead)\b", re.IGNORECASE)


def parse_exco(text: str | None) -> str | None:
    """"exception", "not_compliant", or None when the text is not a decision."""
    t = (text or "").strip()
    if not t or is_agent(t):
        return None
    if _XCO_NO.search(t):
        return "not_compliant"
    if t.endswith("?"):
        return None  # a question back to the team is never a decision
    cleaned = _POSITIVE_NEGATIVES.sub(" ok ", t)
    if _EXPLICIT_NO.search(cleaned) or _BARE_NO.search(cleaned):
        return "not_compliant"
    if _NEGATED_YES.search(cleaned):
        return None if _HOLD.search(cleaned) else "not_compliant"  # "don't approve yet, checking" is a hold
    if _HOLD.search(cleaned):
        return None
    return "exception" if _OK.search(cleaned) else None


def parse_plan(text: str) -> dict:
    t = text.strip()
    approved = (not is_agent(t) and not t.endswith("?") and not _NEGATED_YES.search(t) and not _HOLD.search(t)
                and bool(_APPROVE.search(t)))
    return {"approved": True} if approved else {"approved": False, "feedback": t}


def parse_missing_info(text: str) -> bool:
    return (not is_agent(text) and bool(_UPDATED.search(text))
            and not re.search(r"\bnot\b[^.]*\b(?:updated|added|done|yet)\b", text, re.IGNORECASE))


def parse(waiting_for: str, text: str) -> dict | None:
    if is_agent(text):
        return None
    if waiting_for == "plan_approval":
        return parse_plan(text)
    if waiting_for == "xco_decision":
        decision = parse_exco(text)
        return {"decision": decision, "grounds": text.strip(), "channel": "monday"} if decision else None
    if waiting_for == "missing_info":
        return {"fields": {}} if parse_missing_info(text) else None
    return None
