"""Monday.com GraphQL client: read the item, comment and tag, move the card, set links."""
import json
import os

import httpx

from connectors.auth import secret

API_URL = os.getenv("MONDAY_API_URL", "https://api.monday.com/v2")
API_VERSION = os.getenv("MONDAY_API_VERSION", "2025-04")
STAGE_COLUMN = os.getenv("MONDAY_STAGE_COLUMN_ID", "stage")  # status column holding the Kanban lanes


class MondayError(RuntimeError):
    pass


def gql(query: str, variables: dict | None = None) -> dict:
    r = httpx.post(
        API_URL,
        json={"query": query, "variables": variables or {}},
        headers={"Authorization": secret("monday-api-key"), "API-Version": API_VERSION},
        timeout=30,
    )
    r.raise_for_status()
    data = r.json()
    if data.get("errors"):
        raise MondayError(data["errors"])
    return data["data"]


def get_item(item_id: str) -> dict:
    data = gql(
        "query ($id: [ID!]) { items(ids: $id) { id name board { id } "
        "column_values { id text value } } }",
        {"id": [item_id]},
    )
    item = data["items"][0]
    fields = {cv["id"]: cv["text"] for cv in item["column_values"]}
    return {"id": item["id"], "name": item["name"], "board_id": item["board"]["id"], "fields": fields}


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
