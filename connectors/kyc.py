"""SearchWorks, the organisation's KYC tool (CK-D05, CK-D17).

Only active once SearchWorks has signed off on the agent's access and issued it its own credentials (CK-D13):
until then `fetch_report` returns None and the rep drops the SearchWorks PDF in the screening's 04 Compliance
folder, which the agent reads instead. SearchWorks' API shape is not documented publicly: the base URL and the
report path are configuration, to be filled in from SearchWorks' documentation. [confirm with SearchWorks]
"""
import os

import httpx

from connectors.auth import secret


def configured() -> bool:
    return bool(os.getenv("SEARCHWORKS_API_URL"))


def fetch_report(name: str, registration: str | None) -> tuple[str, bytes] | None:
    if not configured():
        return None
    path = os.getenv("SEARCHWORKS_REPORT_PATH", "/company/report")
    params = {"registrationNumber": registration or "", "name": name}
    r = httpx.get(os.environ["SEARCHWORKS_API_URL"].rstrip("/") + path, params=params, timeout=120,
                  headers={"Authorization": f"Bearer {secret('searchworks-api-key')}", "Accept": "application/pdf"})
    if r.status_code == 404:
        return None
    r.raise_for_status()
    safe = "".join(c for c in (registration or name) if c.isalnum() or c in "-_")
    return f"SearchWorks report {safe}.pdf", r.content
