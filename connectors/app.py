"""Connectors service: the Coordinator's hands. One FastAPI app, internal ingress only."""
import os

from fastapi import FastAPI, Request
from fastapi.responses import Response
from pydantic import BaseModel

from connectors import monday, sharepoint

app = FastAPI(title="SAE Screening Connectors")
BOARD_ID = os.getenv("MONDAY_BOARD_ID", "")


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
