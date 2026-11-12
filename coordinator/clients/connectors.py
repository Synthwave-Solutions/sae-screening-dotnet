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
    # Slack, the EXCO channel (CK-D08)
    def slack_post_flag(self, text: str, screening_id: str) -> dict: ...
    """Returns {"channel", "ts", "permalink"}."""
    def slack_reply(self, thread_ts: str, text: str) -> None: ...
    def slack_upload(self, thread_ts: str, filename: str, content: bytes, comment: str = "") -> None: ...
    def slack_replies(self, thread_ts: str) -> list[dict]: ...
    def slack_screening_for_thread(self, thread_ts: str) -> str | None: ...
    def slack_user_name(self, user_id: str) -> str: ...
    # SearchWorks (CK-D05), None until SearchWorks signs off on API access
    def searchworks_report(self, name: str, registration: str | None) -> tuple[str, bytes] | None: ...
    # Monday board, for monitoring and the EXCO polling fallback
    def list_items(self) -> list[dict]: ...
    # Research tools for the agents
    def web_search(self, query: str, max_results: int = 8, topic: str = "general", **kw) -> list[dict]: ...
    def web_extract(self, urls: list[str], query: str | None = None) -> list[dict]: ...
    def sharepoint_search(self, query: str, limit: int = 20) -> list[dict]: ...
    def sharepoint_read_text(self, path: str) -> str: ...
    def searchworks(self, search: str, name: str, registration: str | None = None) -> tuple[str, bytes] | None: ...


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

    def slack_post_flag(self, text, screening_id):
        return self._post("/slack/flags", {"text": text, "screening_id": screening_id})

    def slack_reply(self, thread_ts, text):
        self._post(f"/slack/threads/{thread_ts}/replies", {"text": text})

    def slack_upload(self, thread_ts, filename, content, comment=""):
        r = self._http.post(f"/slack/threads/{thread_ts}/files", params={"filename": filename, "comment": comment},
                            content=content)
        r.raise_for_status()

    def slack_replies(self, thread_ts):
        r = self._http.get(f"/slack/threads/{thread_ts}/replies")
        r.raise_for_status()
        return r.json()["messages"]

    def slack_screening_for_thread(self, thread_ts):
        r = self._http.get(f"/slack/threads/{thread_ts}/screening")
        r.raise_for_status()
        return r.json()["screening_id"]

    def slack_user_name(self, user_id):
        r = self._http.get(f"/slack/users/{user_id}")
        r.raise_for_status()
        return r.json()["name"]

    def searchworks_report(self, name, registration):
        r = self._http.get("/kyc/searchworks/report", params={"name": name, "registration": registration or ""})
        if r.status_code == 404:
            return None
        r.raise_for_status()
        return r.headers.get("x-filename", "SearchWorks report.pdf"), r.content

    def list_items(self):
        r = self._http.get("/monday/items")
        r.raise_for_status()
        return r.json()["items"]

    def web_search(self, query, max_results=8, topic="general", **kw):
        return self._post("/research/search", {"query": query, "max_results": max_results, "topic": topic, **kw})["results"]

    def web_extract(self, urls, query=None):
        return self._post("/research/extract", {"urls": urls, "query": query})["results"]

    def sharepoint_search(self, query, limit=20):
        r = self._http.get("/sharepoint/search", params={"q": query, "limit": limit})
        r.raise_for_status()
        return r.json()["results"]

    def sharepoint_read_text(self, path):
        r = self._http.get("/sharepoint/text", params={"path": path})
        r.raise_for_status()
        return r.json()["text"]

    def searchworks(self, search, name, registration=None):
        r = self._http.get(f"/kyc/searchworks/{search}", params={"name": name, "registration": registration or ""})
        if r.status_code == 404:
            return None
        r.raise_for_status()
        return r.headers.get("x-filename", f"SearchWorks {search}"), r.content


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
    slack: list[dict] = field(default_factory=list)  # every message posted, flags and thread replies
    slack_threads: dict[str, list[dict]] = field(default_factory=dict)  # thread ts -> replies from people
    searchworks_reports: dict[str, tuple[str, bytes]] = field(default_factory=dict)  # registration -> report
    web: dict[str, list[dict]] = field(default_factory=dict)  # query keyword -> results (tests)
    web_pages: dict[str, str] = field(default_factory=dict)  # url -> content
    fail_uploads_containing: str | None = None  # a SharePoint outage for paths containing this text
    broken_threads: set[str] = field(default_factory=set)  # Slack threads whose replies cannot be read
    slack_down: bool = False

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
        from connectors.paths import safe_name

        path = f"Environmental Screenings/{safe_name(f'{site_name} {site_id}'.strip())}"
        return path, f"https://sharepoint.local/{path}"

    def upload_file(self, folder_path, filename, content):
        from connectors.paths import checked, safe_name

        if self.fail_uploads_containing and self.fail_uploads_containing in f"{folder_path}/{filename}":
            raise httpx.HTTPError("SharePoint 503")
        key = f"{checked(folder_path)}/{safe_name(filename)}"
        self.files[key] = content
        return f"https://sharepoint.local/{key}"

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

    def slack_post_flag(self, text, screening_id):
        if self.slack_down:
            raise httpx.HTTPError("slack down")
        ts = f"{1700000000 + len(self.slack)}.000100"
        self.slack.append({"kind": "flag", "ts": ts, "text": text, "screening_id": screening_id})
        self.slack_threads.setdefault(ts, [])
        return {"channel": "CEXCO", "ts": ts, "permalink": f"https://slack.local/archives/CEXCO/p{ts.replace('.', '')}"}

    def slack_reply(self, thread_ts, text):
        self.slack.append({"kind": "reply", "thread_ts": thread_ts, "text": text})

    def slack_upload(self, thread_ts, filename, content, comment=""):
        self.slack.append({"kind": "file", "thread_ts": thread_ts, "filename": filename, "size": len(content)})

    def slack_replies(self, thread_ts):
        if thread_ts in self.broken_threads:
            raise httpx.HTTPError("thread_not_found")
        return list(self.slack_threads.get(thread_ts, []))

    def slack_screening_for_thread(self, thread_ts):
        return next((m["screening_id"] for m in self.slack if m.get("kind") == "flag" and m["ts"] == thread_ts), None)

    def slack_user_name(self, user_id):
        return {"U_EXCO": "EXCO member"}.get(user_id, user_id)

    def searchworks_report(self, name, registration):
        return self.searchworks_reports.get(registration or name)

    def searchworks(self, search, name, registration=None):
        return self.searchworks_reports.get(f"{search}:{registration or name}") or (
            self.searchworks_reports.get(registration or name) if search == "company_report" else None)

    def web_search(self, query, max_results=8, topic="general", **kw):
        q = query.lower()
        return [r for key, rs in self.web.items() if key.lower() in q for r in rs][:max_results]

    def web_extract(self, urls, query=None):
        return [{"url": u, "content": self.web_pages.get(u, "")} for u in urls]

    def sharepoint_search(self, query, limit=20):
        q = query.lower()
        return [{"path": k, "name": k.rsplit("/", 1)[-1]} for k in self.files
                if q in k.lower() or q in self.files[k][:5000].decode("utf-8", "ignore").lower()][:limit]

    def sharepoint_read_text(self, path):
        from connectors.textract import to_text

        return to_text(self.files[path], path.rsplit("/", 1)[-1])

    def list_items(self):
        return [{"id": k, "name": v.get("name", k), "fields": v["fields"]} for k, v in self.items.items()]


class SignedConnectors:
    """Signs every comment the agent posts with the agent marker, so the agent's own comments are never read as
    answers by the Monday webhook (review finding 1). Everything else passes through."""

    def __init__(self, inner) -> None:
        self._inner = inner

    @property
    def inner(self):
        return self._inner

    def comment(self, item_id, body, mention_user_ids=None):
        from coordinator.commands import sign

        return self._inner.comment(item_id, sign(body), mention_user_ids)

    def __getattr__(self, name):
        return getattr(self._inner, name)


def signed(c):
    return c if isinstance(c, SignedConnectors) else SignedConnectors(c)
