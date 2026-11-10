"""Monday.com GraphQL client: read the item, comment and tag, move the card, set links."""
import json
import os

import httpx

from connectors.monday_oauth import access_token

API_URL = os.getenv("MONDAY_API_URL", "https://api.monday.com/v2")
API_VERSION = os.getenv("MONDAY_API_VERSION", "2025-04")
STAGE_COLUMN = os.getenv("MONDAY_STAGE_COLUMN_ID", "stage")  # status column holding the Kanban lanes


class MondayError(RuntimeError):
    pass


def gql(query: str, variables: dict | None = None) -> dict:
    r = httpx.post(
        API_URL,
        json={"query": query, "variables": variables or {}},
        headers={"Authorization": access_token(), "API-Version": API_VERSION},
        timeout=30,
    )
    r.raise_for_status()
    data = r.json()
    if data.get("errors"):
        raise MondayError(data["errors"])
    return data["data"]


def _field(cv: dict):
    """People columns become the first user id (for mentions); everything else its display text."""
    if cv.get("value"):
        try:
            value = json.loads(cv["value"])
        except (TypeError, ValueError):
            value = None
        if isinstance(value, dict) and value.get("personsAndTeams"):
            return str(value["personsAndTeams"][0]["id"])
        if isinstance(value, dict) and value.get("files"):
            return value["files"][0].get("name")
    return cv["text"]


def get_item(item_id: str) -> dict:
    data = gql(
        "query ($id: [ID!]) { items(ids: $id) { id name board { id } "
        "column_values { id text value } } }",
        {"id": [item_id]},
    )
    item = data["items"][0]
    fields = {cv["id"]: _field(cv) for cv in item["column_values"]}
    return {"id": item["id"], "name": item["name"], "board_id": item["board"]["id"], "fields": fields}


def get_item_file(item_id: str, column: str) -> tuple[str, bytes] | None:
    """Download the first file in a file column (the KML or shapefile of the request)."""
    data = gql(
        "query ($id: [ID!], $col: [String!]) { items(ids: $id) { column_values(ids: $col) { value } } }",
        {"id": [item_id], "col": [column]},
    )
    raw = data["items"][0]["column_values"][0]["value"]
    files = json.loads(raw).get("files", []) if raw else []
    if not files:
        return None
    asset = gql("query ($ids: [ID!]!) { assets(ids: $ids) { name public_url } }",
                {"ids": [str(files[0]["assetId"])]})["assets"][0]
    r = httpx.get(asset["public_url"], timeout=60, follow_redirects=True)
    r.raise_for_status()
    return asset["name"], r.content


def comment(item_id: str, body: str, mention_user_ids: list[str] | None = None) -> str:
    mentions = [{"id": int(u), "type": "User"} for u in (mention_user_ids or [])]
    data = gql(
        "mutation ($item: ID!, $body: String!, $mentions: [UpdateMention]) "
        "{ create_update(item_id: $item, body: $body, mentions_list: $mentions) { id } }",
        {"item": item_id, "body": body, "mentions": mentions or None},
    )
    return data["create_update"]["id"]


def move_to_lane(board_id: str, item_id: str, lane: str) -> None:
    gql(
        "mutation ($board: ID!, $item: ID!, $col: String!, $val: String!) "
        "{ change_simple_column_value(board_id: $board, item_id: $item, column_id: $col, value: $val) { id } }",
        {"board": board_id, "item": item_id, "col": STAGE_COLUMN, "val": lane},
    )


def set_link(board_id: str, item_id: str, column: str, url: str, text: str) -> None:
    gql(
        "mutation ($board: ID!, $item: ID!, $col: String!, $val: JSON!) "
        "{ change_column_value(board_id: $board, item_id: $item, column_id: $col, value: $val) { id } }",
        {"board": board_id, "item": item_id, "col": column, "val": json.dumps({"url": url, "text": text})},
    )


def list_items(board_id: str, limit: int = 500) -> list[dict]:
    """Every item on the board with its fields (monitoring and the EXCO polling fallback)."""
    out, cursor = [], None
    query = ("query ($board: [ID!], $cursor: String) { boards(ids: $board) { items_page(limit: 100, cursor: $cursor) "
             "{ cursor items { id name column_values { id text value } } } } }")
    while True:
        page = gql(query, {"board": [board_id], "cursor": cursor})["boards"][0]["items_page"]
        for item in page["items"]:
            out.append({"id": item["id"], "name": item["name"],
                        "fields": {cv["id"]: _field(cv) for cv in item["column_values"]}})
        cursor = page.get("cursor")
        if not cursor or len(out) >= limit:
            return out
