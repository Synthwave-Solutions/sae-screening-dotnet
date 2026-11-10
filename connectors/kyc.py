"""SearchWorks, the organisation's KYC tool (CK-D05, ADR-47: SearchWorks IS the KYC check).

Configured by config/searchworks.yaml (paths and auth from SearchWorks' documentation) and SEARCHWORKS_API_URL.
Until SearchWorks signs off on the agent's access (ADR-42) nothing is called: the rep drops the SearchWorks PDF
in the screening's 04 Compliance folder and the agent reads that.
"""
import json
import os
import time
from functools import lru_cache
from pathlib import Path

import httpx
import yaml

from connectors.auth import secret

CONFIG = Path(__file__).parents[1] / "config" / "searchworks.yaml"
_TOKEN: dict = {}


def configured() -> bool:
    return bool(os.getenv("SEARCHWORKS_API_URL"))


@lru_cache
def config() -> dict:
    return yaml.safe_load(CONFIG.read_text())


def _auth_headers() -> dict:
    auth = config()["auth"]
    if auth["type"] == "header":
        return {auth.get("header") or "x-api-key": secret("searchworks-api-key")}
    if auth["type"] == "bearer":
        return {"Authorization": f"Bearer {secret('searchworks-api-key')}"}
    if not _TOKEN or _TOKEN["exp"] < time.time():  # oauth_client_credentials
        r = httpx.post(auth["token_url"], timeout=30, data={
            "grant_type": "client_credentials", "client_id": os.environ["SEARCHWORKS_CLIENT_ID"],
            "client_secret": secret("searchworks-api-key"), **({"scope": auth["scope"]} if auth.get("scope") else {})})
        r.raise_for_status()
        body = r.json()
        _TOKEN.update(token=body["access_token"], exp=time.time() + float(body.get("expires_in", 3600)) - 60)
    return {"Authorization": f"Bearer {_TOKEN['token']}"}


def _fill(template, values: dict):
    if isinstance(template, dict):
        return {k: _fill(v, values) for k, v in template.items()}
    if isinstance(template, str):
        return template.format(**{k: (v or "") for k, v in values.items()})
    return template


def call(search: str, name: str = "", registration: str | None = None) -> tuple[str, bytes] | None:
    """Run one configured search. Returns (filename, content) or None when not configured or no match."""
    if not configured():
        return None
    spec = config()["searches"][search]
    values = {"name": name, "registration": registration or ""}
    url = os.environ["SEARCHWORKS_API_URL"].rstrip("/") + spec["path"]
    accept = "application/pdf" if spec.get("returns") == "pdf" else "application/json"
    r = httpx.request(spec.get("method", "GET"), url, timeout=120, headers=_auth_headers() | {"Accept": accept},
                      params=_fill(spec.get("params"), values) if spec.get("params") else None,
                      json=_fill(spec.get("body"), values) if spec.get("body") else None)
    if r.status_code == 404:
        return None
    r.raise_for_status()
    safe = "".join(c for c in (registration or name) if c.isalnum() or c in "-_")[:40]
    is_pdf = r.headers.get("content-type", "").startswith("application/pdf")
    ext = "pdf" if is_pdf else "json"
    content = r.content if is_pdf else json.dumps(r.json(), indent=2).encode()
    return f"SearchWorks {search.replace('_', ' ')} {safe}.{ext}", content


def fetch_report(name: str, registration: str | None) -> tuple[str, bytes] | None:
    """The KYC evidence for one company: the report, plus the compliance screening when configured."""
    return call("company_report", name, registration)
