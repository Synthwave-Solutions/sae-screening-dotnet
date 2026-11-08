"""Connectors service: the Coordinator's hands. One FastAPI app, internal ingress only."""
import os
from pathlib import Path

from fastapi import FastAPI, HTTPException, Request
from fastapi.responses import Response
from pydantic import BaseModel

from connectors import monday, sharepoint
from specialists.spatial.runner import load_catalogue

app = FastAPI(title="SAE Screening Connectors")
BOARD_ID = os.getenv("MONDAY_BOARD_ID", "")
LAYERS_PATH = os.getenv("SHAREPOINT_LAYERS_PATH", "")  # where Gabby moved the screening layers
LAYERS_CACHE = Path(os.getenv("LAYERS_CACHE", "/tmp/sae-layers"))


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
    if not LAYERS_PATH or not any(e.get("buffer_m") is not None for e in catalogue["layers"]):
        from specialists.spatial.agent import run_on_geojson

        return run_on_geojson(body.site_geojson, body.screening_type, None, catalogue)
    from specialists.spatial.qgis_runner import run_model_qgis

    sharepoint.download_folder(LAYERS_PATH, LAYERS_CACHE)
    findings = run_model_qgis(body.site_geojson, body.screening_type, catalogue, LAYERS_CACHE)
    return {"status": "done", "catalogue_version": catalogue["version"], "findings": findings,
            "source": f"Spatial model over {LAYERS_PATH}", "for_gabby": [f for f in findings if f["needs_human"]]}
