"""Thin clients from the Coordinator to the connectors service.

`Connectors` is the contract. `HttpConnectors` calls the FastAPI connectors service; `FakeConnectors`
keeps everything in memory so the graph runs end to end locally and in tests, without Monday or SharePoint.
"""
from dataclasses import dataclass, field
from typing import Protocol

import httpx


class Connectors(Protocol):
    # Monday
    def get_item(self, item_id: str) -> dict: ...
    def comment(self, item_id: str, body: str, mention_user_ids: list[str] | None = None) -> str: ...
    def move_to_lane(self, item_id: str, lane: str) -> None: ...
    def set_link(self, item_id: str, column: str, url: str, text: str) -> None: ...
    def get_item_file(self, item_id: str, column: str) -> tuple[str, bytes] | None: ...
    # SharePoint
    def create_screening_folder(self, site_name: str, site_id: str) -> tuple[str, str]: ...
    """Returns (folder_path for Graph calls, web_url for people)."""
    def upload_file(self, folder_path: str, filename: str, content: bytes) -> str: ...
    def read_file(self, folder_path: str, filename: str) -> bytes: ...
    def list_files(self, folder_path: str) -> list[str]: ...
    # Spatial model (PyQGIS runner in the connectors service)
    def run_spatial_model(self, site_geojson: dict, screening_type: str) -> dict: ...


class HttpConnectors:
    def __init__(self, base_url: str, timeout: float = 60.0) -> None:
        self._http = httpx.Client(base_url=base_url, timeout=timeout)

    def _post(self, path: str, payload: dict) -> dict:
        r = self._http.post(path, json=payload)
        r.raise_for_status()
        return r.json()

    def get_item(self, item_id: str) -> dict:
        r = self._http.get(f"/monday/items/{item_id}")
        r.raise_for_status()
        return r.json()

    def comment(self, item_id, body, mention_user_ids=None):
        return self._post(f"/monday/items/{item_id}/comments", {"body": body, "mention_user_ids": mention_user_ids or []})["id"]

    def move_to_lane(self, item_id, lane):
        self._post(f"/monday/items/{item_id}/lane", {"lane": lane})

    def set_link(self, item_id, column, url, text):
        self._post(f"/monday/items/{item_id}/link", {"column": column, "url": url, "text": text})

    def get_item_file(self, item_id, column):
        r = self._http.get(f"/monday/items/{item_id}/files/{column}")
        if r.status_code == 404:
            return None
        r.raise_for_status()
        return r.headers.get("x-filename", "file"), r.content

    def list_files(self, folder_path):
        r = self._http.get("/sharepoint/folders", params={"folder_path": folder_path})
        r.raise_for_status()
        return r.json()["files"]

    def run_spatial_model(self, site_geojson, screening_type):
        return self._post("/spatial/run", {"site_geojson": site_geojson, "screening_type": screening_type})

    def create_screening_folder(self, site_name, site_id):
        out = self._post("/sharepoint/screening-folders", {"site_name": site_name, "site_id": site_id})
        return out["path"], out["url"]

    def upload_file(self, folder_path, filename, content):
        r = self._http.post("/sharepoint/files", params={"folder_path": folder_path, "filename": filename}, content=content)
        r.raise_for_status()
        return r.json()["url"]

    def read_file(self, folder_path, filename):
        r = self._http.get("/sharepoint/files", params={"folder_path": folder_path, "filename": filename})
        r.raise_for_status()
        return r.content


@dataclass
class FakeConnectors:
    """In-memory stand-in. Records every call so tests can assert on what the agent did."""

    items: dict[str, dict] = field(default_factory=dict)
    comments: list[dict] = field(default_factory=list)
    lanes: dict[str, str] = field(default_factory=dict)
    links: dict[str, dict] = field(default_factory=dict)
    files: dict[str, bytes] = field(default_factory=dict)
    layers: dict | None = None  # catalogue layer id -> [(shapely geometry in metres, attrs)]
    catalogue: dict | None = None

    def get_item(self, item_id):
        return self.items[item_id]

    def comment(self, item_id, body, mention_user_ids=None):
        self.comments.append({"item_id": item_id, "body": body, "mentions": mention_user_ids or []})
        return f"c{len(self.comments)}"

    def move_to_lane(self, item_id, lane):
        self.lanes[item_id] = lane

    def set_link(self, item_id, column, url, text):
        self.links.setdefault(item_id, {})[column] = {"url": url, "text": text}

    def create_screening_folder(self, site_name, site_id):
        path = f"Environmental Screenings/{site_name} {site_id}"
        return path, f"https://sharepoint.local/{path}"

    def upload_file(self, folder_path, filename, content):
        self.files[f"{folder_path}/{filename}"] = content
        return f"https://sharepoint.local/{folder_path}/{filename}"

    def read_file(self, folder_path, filename):
        return self.files[f"{folder_path}/{filename}"]

    def list_files(self, folder_path):
        prefix = folder_path.rstrip("/") + "/"
        return sorted(k[len(prefix):] for k in self.files if k.startswith(prefix) and "/" not in k[len(prefix):])

    def get_item_file(self, item_id, column):
        return self.items[item_id].get("files", {}).get(column)

    def run_spatial_model(self, site_geojson, screening_type):
        from specialists.spatial.agent import run_on_geojson

        return run_on_geojson(site_geojson, screening_type, self.layers, self.catalogue)
