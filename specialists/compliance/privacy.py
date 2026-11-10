"""POPIA (CK-D15): personal data stays in the check document. Everything that leaves it goes through `redact`.

Redacted: South African ID numbers (13 digits, Luhn-valid), passport-like numbers next to the word passport,
email addresses and phone numbers. Company registration numbers (YYYY/NNNNNN/NN) are not personal data.
"""
import re

_SA_ID = re.compile(r"(?<!\d)(\d{13})(?!\d)")
_PASSPORT = re.compile(r"(passport\s*(?:no\.?|number)?\s*[:#]?\s*)([A-Z0-9]{6,10})", re.IGNORECASE)
_EMAIL = re.compile(r"[\w.+-]+@[\w-]+\.[\w.-]+")
_PHONE = re.compile(r"(?<![\w/])(?:\+27|0)(?:[\s-]?\d){9}(?![\w/])")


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
        return text
    text = _SA_ID.sub(lambda m: "[ID number]" if _luhn_ok(m.group(1)) else m.group(1), text)
    text = _PASSPORT.sub(lambda m: m.group(1) + "[passport number]", text)
    text = _EMAIL.sub("[email]", text)
    return _PHONE.sub("[phone]", text)


def contains_personal_data(text: str) -> bool:
    return redact(text) != text
