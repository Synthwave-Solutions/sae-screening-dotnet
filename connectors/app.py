"""Connectors service: the Coordinator's hands. One FastAPI app, internal ingress only."""
import os
from pathlib import Path

from fastapi import FastAPI, HTTPException, Request
from fastapi.responses import Response
from pydantic import BaseModel

from connectors import kyc, monday, sharepoint, slack, tavily
from specialists.spatial.runner import load_catalogue

app = FastAPI(title="SAE Screening Connectors")
BOARD_ID = os.getenv("MONDAY_BOARD_ID", "")
LAYERS_PATH = os.getenv("SHAREPOINT_LAYERS_PATH", "")  # where Gabby moved the screening layers
LAYERS_CACHE = Path(os.getenv("LAYERS_CACHE", "/tmp/sae-layers"))
# The layers mounted from Azure Files (about 7 GB, set up by the platform team): read in place, no mirroring.
LAYERS_LOCAL_PATH = os.getenv("LAYERS_LOCAL_PATH", "")


class CommentIn(BaseModel):
    body: str
    mention_user_ids: list[str] = []


class LaneIn(BaseModel):
    lane: str


class LinkIn(BaseModel):
    column: str
    url: str
    text: str


class FolderIn(BaseModel):
    site_name: str
    site_id: str


@app.get("/health")
def health() -> dict:
    return {"status": "ok"}


@app.get("/monday/items/{item_id}")
def get_item(item_id: str) -> dict:
    return monday.get_item(item_id)


@app.post("/monday/items/{item_id}/comments")
def comment(item_id: str, body: CommentIn) -> dict:
    return {"id": monday.comment(item_id, body.body, body.mention_user_ids)}


@app.post("/monday/items/{item_id}/lane")
def lane(item_id: str, body: LaneIn) -> dict:
    monday.move_to_lane(BOARD_ID, item_id, body.lane)
    return {"ok": True}


@app.post("/monday/items/{item_id}/link")
def link(item_id: str, body: LinkIn) -> dict:
    monday.set_link(BOARD_ID, item_id, body.column, body.url, body.text)
    return {"ok": True}


@app.post("/sharepoint/screening-folders")
def folder(body: FolderIn) -> dict:
    path, url = sharepoint.create_screening_folder(body.site_name, body.site_id)
    return {"path": path, "url": url}


@app.post("/sharepoint/files")
async def upload(folder_path: str, filename: str, request: Request) -> dict:
    return {"url": sharepoint.upload_file(folder_path, filename, await request.body())}


@app.get("/sharepoint/files")
def download(folder_path: str, filename: str) -> Response:
    return Response(sharepoint.read_file(folder_path, filename), media_type="application/octet-stream")


class SpatialIn(BaseModel):
    site_geojson: dict
    screening_type: str


@app.get("/monday/items/{item_id}/files/{column}")
def item_file(item_id: str, column: str) -> Response:
    got = monday.get_item_file(item_id, column)
    if got is None:
        raise HTTPException(404, "no file")
    name, content = got
    return Response(content, media_type="application/octet-stream", headers={"x-filename": name})


@app.get("/sharepoint/folders")
def folder_files(folder_path: str) -> dict:
    return {"files": sharepoint.list_files(folder_path)}


@app.post("/spatial/run")
def spatial_run(body: SpatialIn) -> dict:
    """Mirror the layers, then run the standard model through PyQGIS."""
    catalogue = load_catalogue()
    if not (LAYERS_PATH or LAYERS_LOCAL_PATH) or not any(e.get("buffer_m") is not None for e in catalogue["layers"]):
        from specialists.spatial.agent import run_on_geojson

        return run_on_geojson(body.site_geojson, body.screening_type, None, catalogue)
    from specialists.spatial.qgis_runner import run_model_qgis

    root = Path(LAYERS_LOCAL_PATH) if LAYERS_LOCAL_PATH else LAYERS_CACHE
    if not LAYERS_LOCAL_PATH:
        sharepoint.download_folder(LAYERS_PATH, LAYERS_CACHE)
    findings = run_model_qgis(body.site_geojson, body.screening_type, catalogue, root)
    return {"status": "done", "catalogue_version": catalogue["version"], "findings": findings,
            "source": f"Spatial model over {LAYERS_LOCAL_PATH or LAYERS_PATH}", "for_gabby": [f for f in findings if f["needs_human"]]}


# ---- Slack: the EXCO channel (CK-D08) ------------------------------------------------------------------
class FlagIn(BaseModel):
    text: str
    screening_id: str


class ReplyIn(BaseModel):
    text: str


@app.post("/slack/flags")
def slack_flag(body: FlagIn) -> dict:
    return slack.post_flag(body.text, body.screening_id)


@app.post("/slack/threads/{ts}/replies")
def slack_reply(ts: str, body: ReplyIn) -> dict:
    return {"ts": slack.reply(ts, body.text)}


@app.post("/slack/threads/{ts}/files")
async def slack_file(ts: str, filename: str, request: Request, comment: str = "") -> dict:
    slack.upload_file(ts, filename, await request.body(), comment)
    return {"ok": True}


@app.get("/slack/threads/{ts}/replies")
def slack_replies(ts: str) -> dict:
    return {"messages": slack.thread_replies(ts)}


@app.get("/slack/threads/{ts}/screening")
def slack_screening(ts: str) -> dict:
    return {"screening_id": slack.screening_for_thread(ts)}


@app.get("/slack/users/{user_id}")
def slack_user(user_id: str) -> dict:
    return {"name": slack.user_name(user_id)}


# ---- SearchWorks (CK-D05, CK-D17) ------------------------------------------------------------------------
@app.get("/kyc/searchworks/report")
def searchworks_report(name: str, registration: str = "") -> Response:
    got = kyc.fetch_report(name, registration or None)
    if got is None:
        raise HTTPException(404, "no report (SearchWorks API not configured or no match)")
    filename, content = got
    return Response(content, media_type="application/pdf", headers={"x-filename": filename})


# ---- Monday: the board, for monitoring and the EXCO polling fallback ------------------------------------
@app.get("/monday/items")
def board_items() -> dict:
    return {"items": monday.list_items(BOARD_ID)}


# ---- Research tools for the agents: Tavily, SharePoint search and read, SearchWorks lookups ---------------
class SearchIn(BaseModel):
    query: str
    max_results: int = 8
    topic: str = "general"
    include_domains: list[str] = []
    exclude_domains: list[str] = []
    time_range: str | None = None


class ExtractIn(BaseModel):
    urls: list[str]
    query: str | None = None


@app.post("/research/search")
def research_search(body: SearchIn) -> dict:
    if not tavily.configured():
        raise HTTPException(503, "Tavily is not configured")
    return {"results": tavily.search(body.query, body.max_results, body.topic, body.include_domains or None,
                                     body.exclude_domains or None, body.time_range)}


@app.post("/research/extract")
def research_extract(body: ExtractIn) -> dict:
    if not tavily.configured():
        raise HTTPException(503, "Tavily is not configured")
    return {"results": tavily.extract(body.urls, body.query)}


@app.get("/sharepoint/search")
def sharepoint_search(q: str, limit: int = 20) -> dict:
    return {"results": sharepoint.search(q, limit)}


@app.get("/sharepoint/text")
def sharepoint_text(path: str) -> dict:
    try:
        return {"path": path, "text": sharepoint.read_text(path)}
    except PermissionError as exc:
        raise HTTPException(403, str(exc)) from exc


@app.get("/kyc/searchworks/{search}")
def searchworks_search(search: str, name: str = "", registration: str = "") -> Response:
    if search not in kyc.config()["searches"]:
        raise HTTPException(404, f"unknown SearchWorks search {search}")
    got = kyc.call(search, name, registration or None)
    if got is None:
        raise HTTPException(404, "no result (SearchWorks not configured or no match)")
    filename, content = got
    kind = "application/pdf" if filename.endswith(".pdf") else "application/json"
    return Response(content, media_type=kind, headers={"x-filename": filename})
