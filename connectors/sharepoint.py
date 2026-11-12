"""SharePoint through Microsoft Graph with the service principal (Sites.Selected, scoped to the screening site).

The site and the screenings path are configuration, not code: the metadata migration will move them.
"""
import os
from urllib.parse import quote

import httpx

from connectors.auth import graph_credential
from connectors.paths import checked, is_safe, safe_name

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
    name = safe_name(f"{site_name} {site_id}".strip())
    folder = _create(_base_path(), name)
    for sub in SUBFOLDERS:
        _create(f"{_base_path()}/{name}", sub)
    return f"{_base_path()}/{name}", folder["webUrl"]


def upload_file(folder_path: str, filename: str, content: bytes) -> str:
    """Small files (< 4 MB). Larger files need an upload session."""
    url = f"{_drive_root()}:/{quote(checked(folder_path) + '/' + safe_name(filename))}:/content"
    r = httpx.put(url, headers=_headers(), content=content, timeout=60)
    r.raise_for_status()
    return r.json()["webUrl"]


def read_file(folder_path: str, filename: str) -> bytes:
    url = f"{_drive_root()}:/{quote(checked(folder_path + '/' + filename))}:/content"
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


def research_roots() -> list[str]:
    """Folders the agents may search and read (least privilege inside the site): the screenings, and the
    knowledge folders (Annexure A, IFC criteria, the screening method), comma separated."""
    roots = os.getenv("SHAREPOINT_RESEARCH_PATHS") or _base_path()
    return [r.strip().strip("/") for r in roots.split(",") if r.strip()]


def _allowed(path: str) -> bool:
    if not is_safe(path):  # ".." could otherwise climb out of a research root
        return False
    p = checked(path)
    return any(p == r or p.startswith(r + "/") for r in research_roots())


def search(query: str, limit: int = 20) -> list[dict]:
    """Search file names and content in the site's document library, within the research roots."""
    q = query.replace("'", "''")
    url = f"{GRAPH}/sites/{os.environ['SHAREPOINT_SITE_ID']}/drive/root/search(q='{quote(q)}')"
    r = httpx.get(url, headers=_headers(), timeout=30, params={"$top": 50})
    r.raise_for_status()
    out = []
    for item in r.json().get("value", []):
        if "file" not in item:
            continue
        parent = item.get("parentReference", {}).get("path", "").split("root:", 1)[-1].strip("/")
        path = f"{parent}/{item['name']}".strip("/")
        if _allowed(path):
            out.append({"path": path, "name": item["name"], "url": item.get("webUrl"),
                        "modified": item.get("lastModifiedDateTime")})
        if len(out) >= limit:
            break
    return out


def read_text(path: str) -> str:
    if not _allowed(path):
        raise PermissionError(f"{path} is outside the folders the agents may read")
    from connectors.textract import to_text

    folder, _, name = path.strip("/").rpartition("/")
    return to_text(read_file(folder, name), name)
