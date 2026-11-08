"""SharePoint through Microsoft Graph with the service principal (Sites.Selected, scoped to the screening site).

The site and the screenings path are configuration, not code: the metadata migration will move them.
"""
import os
from urllib.parse import quote

import httpx

from connectors.auth import graph_credential

GRAPH = "https://graph.microsoft.com/v1.0"
SUBFOLDERS = ["01 Request", "02 Spatial", "03 DFFE", "04 Compliance", "05 Report"]  # [confirm with Gabby]


def _headers() -> dict:
    token = graph_credential().get_token("https://graph.microsoft.com/.default").token
    return {"Authorization": f"Bearer {token}"}


def _drive_root() -> str:
    return f"{GRAPH}/sites/{os.environ['SHAREPOINT_SITE_ID']}/drive/root"


def _base_path() -> str:
    return os.getenv("SHAREPOINT_SCREENINGS_PATH", "Environmental Screenings")


def _create(parent_path: str, name: str) -> dict:
    url = f"{_drive_root()}:/{quote(parent_path)}:/children"
    r = httpx.post(url, headers=_headers(), timeout=30,
                   json={"name": name, "folder": {}, "@microsoft.graph.conflictBehavior": "fail"})
    if r.status_code == 409:  # already exists: fetch it, keeps the step idempotent
        r = httpx.get(f"{_drive_root()}:/{quote(parent_path + '/' + name)}", headers=_headers(), timeout=30)
    r.raise_for_status()
    return r.json()


def create_screening_folder(site_name: str, site_id: str) -> tuple[str, str]:
    name = f"{site_name} {site_id}".strip()
    folder = _create(_base_path(), name)
    for sub in SUBFOLDERS:
        _create(f"{_base_path()}/{name}", sub)
    return f"{_base_path()}/{name}", folder["webUrl"]


def upload_file(folder_path: str, filename: str, content: bytes) -> str:
    """Small files (< 4 MB). Larger files need an upload session."""
    url = f"{_drive_root()}:/{quote(folder_path + '/' + filename)}:/content"
    r = httpx.put(url, headers=_headers(), content=content, timeout=60)
    r.raise_for_status()
    return r.json()["webUrl"]


def read_file(folder_path: str, filename: str) -> bytes:
    url = f"{_drive_root()}:/{quote(folder_path + '/' + filename)}:/content"
    r = httpx.get(url, headers=_headers(), timeout=60, follow_redirects=True)
    r.raise_for_status()
    return r.content
