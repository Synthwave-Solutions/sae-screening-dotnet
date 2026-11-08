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


def list_files(folder_path: str) -> list[str]:
    url = f"{_drive_root()}:/{quote(folder_path)}:/children"
    r = httpx.get(url, headers=_headers(), timeout=30)
    if r.status_code == 404:
        return []
    r.raise_for_status()
    return [i["name"] for i in r.json()["value"] if "file" in i]


def download_folder(folder_path: str, dest, recursive: bool = True) -> int:
    """Mirror a SharePoint folder (the screening layers) into a local cache. Returns files written."""
    from pathlib import Path

    dest = Path(dest)
    dest.mkdir(parents=True, exist_ok=True)
    url = f"{_drive_root()}:/{quote(folder_path)}:/children"
    count = 0
    while url:
        r = httpx.get(url, headers=_headers(), timeout=60)
        r.raise_for_status()
        body = r.json()
        for item in body["value"]:
            target = dest / item["name"]
            if "folder" in item and recursive:
                count += download_folder(f"{folder_path}/{item['name']}", target)
            elif "file" in item:
                stamp = item.get("lastModifiedDateTime", "")
                marker = target.with_name(target.name + ".stamp")
                if target.exists() and marker.exists() and marker.read_text() == stamp:
                    continue  # unchanged since the last mirror
                with httpx.stream("GET", item["@microsoft.graph.downloadUrl"], timeout=300) as dl:
                    dl.raise_for_status()
                    with open(target, "wb") as fh:
                        fh.writelines(dl.iter_bytes())
                marker.write_text(stamp)
                count += 1
        url = body.get("@odata.nextLink")
    return count
