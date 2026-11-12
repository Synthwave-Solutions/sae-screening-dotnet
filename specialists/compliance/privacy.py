"""POPIA (CK-D15, ADR-40): personal data stays in the check document. Everything that leaves it goes through `redact`.

Redacted: South African ID numbers (13 digits, Luhn-valid, also written as 6-4-3 groups with spaces or hyphens),
passport numbers next to the word passport, email addresses and phone numbers in the usual South African formats.
Company registration numbers (YYYY/NNNNNN/NN) are not personal data and stay. Same rules as Privacy.cs.
"""
import re

_SA_ID = re.compile(r"(?<![\d/])(\d{6})[\s-]?(\d{4})[\s-]?(\d{3})(?![\d/])")
_PASSPORT = re.compile(r"(passport\s*(?:no\.?|number)?\s*[:#]?\s*)([A-Z0-9]{6,10})", re.IGNORECASE)
_EMAIL = re.compile(r"[\w.+-]+@[\w-]+\.[\w.-]+")
# +27, 27 or 0, then nine digits with optional spaces, dots, hyphens, brackets and "(0)"
_PHONE = re.compile(r"(?<![\w/])(?:\+?27\s*(?:\(0\))?|\(?0)(?:[\s.\-()]*\d){9}(?![\w/])")


def _luhn_ok(digits: str) -> bool:
    total = 0
    for i, ch in enumerate(reversed(digits)):
        n = int(ch)
        if i % 2:
            n = n * 2 - 9 if n * 2 > 9 else n * 2
        total += n
    return total % 10 == 0


def redact(text: str) -> str:
    if not text:
        return text or ""
    text = _SA_ID.sub(lambda m: "[ID number]" if _luhn_ok("".join(m.groups())) else m.group(0), text)
    text = _PASSPORT.sub(lambda m: m.group(1) + "[passport number]", text)
    text = _EMAIL.sub("[email]", text)
    return _PHONE.sub("[phone]", text)


def contains_personal_data(text: str) -> bool:
    return redact(text) != text
