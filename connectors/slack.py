"""Slack Web API for the EXCO channel (CK-D08): post a flag with the check document, read the thread.

The Slack app is the agent's own (CK-D13). Bot scopes: chat:write, files:write, channels:history,
groups:history (private channel), reactions:read, users:read. Manifest: infra/slack-app-manifest.yaml.
Each flag message carries Slack message metadata with the screening id, so a reply in the thread finds its
screening without a lookup table.
"""
import hashlib
import hmac
import os
import time

import httpx

from connectors.auth import secret

API = "https://slack.com/api"
EVENT_TYPE = "sae_screening_flag"


class SlackError(RuntimeError):
    pass


def _token() -> str:
    return secret("slack-bot-token")


def call(method: str, *, json: dict | None = None, params: dict | None = None) -> dict:
    headers = {"Authorization": f"Bearer {_token()}"}
    if json is not None:
        r = httpx.post(f"{API}/{method}", headers=headers | {"Content-Type": "application/json; charset=utf-8"},
                       json=json, timeout=30)
    else:
        r = httpx.get(f"{API}/{method}", headers=headers, params=params or {}, timeout=30)
    r.raise_for_status()
    body = r.json()
    if not body.get("ok"):
        raise SlackError(f"{method}: {body.get('error')}")
    return body


def channel_id() -> str:
    return os.environ["SLACK_EXCO_CHANNEL_ID"]


def post_flag(text: str, screening_id: str, thread_ts: str | None = None) -> dict:
    payload = {"channel": channel_id(), "text": text, "unfurl_links": False,
               "metadata": {"event_type": EVENT_TYPE, "event_payload": {"screening_id": str(screening_id)}}}
    if thread_ts:
        payload["thread_ts"] = thread_ts
    msg = call("chat.postMessage", json=payload)
    link = call("chat.getPermalink", params={"channel": msg["channel"], "message_ts": msg["ts"]})["permalink"]
    return {"channel": msg["channel"], "ts": msg["ts"], "permalink": link}


def reply(thread_ts: str, text: str) -> str:
    return call("chat.postMessage", json={"channel": channel_id(), "text": text, "thread_ts": thread_ts})["ts"]


def upload_file(thread_ts: str, filename: str, content: bytes, comment: str = "") -> None:
    """Files go up in three steps (files.upload is retired): get a URL, send the bytes, complete into the thread."""
    got = call("files.getUploadURLExternal", params={"filename": filename, "length": len(content)})
    r = httpx.post(got["upload_url"], content=content, timeout=120)
    r.raise_for_status()
    call("files.completeUploadExternal", json={
        "files": [{"id": got["file_id"], "title": filename}], "channel_id": channel_id(),
        "thread_ts": thread_ts, **({"initial_comment": comment} if comment else {})})


def thread_replies(thread_ts: str) -> list[dict]:
    body = call("conversations.replies", params={"channel": channel_id(), "ts": thread_ts,
                                                  "include_all_metadata": "true", "limit": 200})
    return body.get("messages", [])


def screening_for_thread(thread_ts: str) -> str | None:
    msgs = call("conversations.replies", params={"channel": channel_id(), "ts": thread_ts, "limit": 1,
                                                  "include_all_metadata": "true"}).get("messages", [])
    meta = (msgs[0].get("metadata") or {}) if msgs else {}
    if meta.get("event_type") == EVENT_TYPE:
        return str(meta["event_payload"]["screening_id"])
    return None


def user_name(user_id: str) -> str:
    try:
        u = call("users.info", params={"user": user_id})["user"]
        return u.get("real_name") or u.get("name") or user_id
    except (SlackError, httpx.HTTPError):
        return user_id


def verify(signing_secret: str, timestamp: str, signature: str, body: bytes, now: float | None = None) -> bool:
    """Slack request signing: v0 HMAC-SHA256 over 'v0:{timestamp}:{body}', within five minutes."""
    try:
        if abs((now or time.time()) - int(timestamp)) > 300:
            return False
    except (TypeError, ValueError):
        return False
    base = b"v0:" + timestamp.encode() + b":" + body
    expected = "v0=" + hmac.new(signing_secret.encode(), base, hashlib.sha256).hexdigest()
    return hmac.compare_digest(expected, signature or "")
