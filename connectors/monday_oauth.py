"""Monday.com OAuth (session 3): Monday no longer issues a service API key for this. The Monday app (set up by
Kyle; client id, client secret and signing secret in Key Vault) is authorised once by a person with access to
the screening board, then the agent uses that token and refreshes it when Monday issues a refresh token.

Flow: GET /oauth/monday/start (coordinator) -> Monday consent screen -> /oauth/monday/callback stores the
token. The token store is Postgres when MONDAY_TOKEN_STORE_URL is set (same database as the checkpointer),
a local file otherwise.
"""
import base64
import hashlib
import hmac
import json
import os
import secrets
import time
from pathlib import Path
from urllib.parse import urlencode

import httpx

from connectors.auth import secret

AUTHORIZE_URL = "https://auth.monday.com/oauth2/authorize"
TOKEN_URL = "https://auth.monday.com/oauth2/token"


class TokenStore:
    def get(self) -> dict | None: ...
    def put(self, token: dict) -> None: ...


class FileTokenStore(TokenStore):
    def __init__(self, path: str) -> None:
        self.path = Path(path)

    def get(self):
        return json.loads(self.path.read_text()) if self.path.exists() else None

    def put(self, token):
        self.path.parent.mkdir(parents=True, exist_ok=True)
        self.path.write_text(json.dumps(token))
        self.path.chmod(0o600)


class PostgresTokenStore(TokenStore):
    DDL = "CREATE TABLE IF NOT EXISTS oauth_tokens (provider TEXT PRIMARY KEY, token JSONB, updated TIMESTAMPTZ)"

    def __init__(self, url: str) -> None:
        import psycopg

        self._url = url
        with psycopg.connect(url, autocommit=True) as c:
            c.execute(self.DDL)

    def get(self):
        import psycopg

        with psycopg.connect(self._url) as c:
            row = c.execute("SELECT token FROM oauth_tokens WHERE provider = 'monday'").fetchone()
        return row[0] if row else None

    def put(self, token):
        import psycopg

        with psycopg.connect(self._url, autocommit=True) as c:
            c.execute("INSERT INTO oauth_tokens (provider, token, updated) VALUES ('monday', %s, now()) "
                      "ON CONFLICT (provider) DO UPDATE SET token = EXCLUDED.token, updated = now()",
                      (json.dumps(token),))


def store() -> TokenStore:
    url = os.getenv("MONDAY_TOKEN_STORE_URL", "")
    return PostgresTokenStore(url) if url else FileTokenStore(os.getenv("MONDAY_TOKEN_FILE", ".monday-token.json"))


def authorize_url(redirect_uri: str, state: str | None = None) -> tuple[str, str]:
    state = state or secrets.token_urlsafe(16)
    q = {"client_id": os.environ["MONDAY_CLIENT_ID"], "redirect_uri": redirect_uri, "state": state}
    if os.getenv("MONDAY_OAUTH_SCOPES"):
        q["scope"] = os.environ["MONDAY_OAUTH_SCOPES"]
    return f"{AUTHORIZE_URL}?{urlencode(q)}", state


def _save(body: dict, previous: dict | None = None) -> dict:
    token = {"access_token": body["access_token"],
             "refresh_token": body.get("refresh_token") or (previous or {}).get("refresh_token"),
             "expires_at": time.time() + float(body["expires_in"]) - 60 if body.get("expires_in") else None,
             "scope": body.get("scope", "")}
    store().put(token)
    return token


def exchange_code(code: str, redirect_uri: str) -> dict:
    r = httpx.post(TOKEN_URL, timeout=30, data={
        "client_id": os.environ["MONDAY_CLIENT_ID"], "client_secret": secret("monday-client-secret"),
        "code": code, "redirect_uri": redirect_uri})
    r.raise_for_status()
    return _save(r.json())


def refresh(token: dict) -> dict:
    r = httpx.post(TOKEN_URL, timeout=30, data={
        "client_id": os.environ["MONDAY_CLIENT_ID"], "client_secret": secret("monday-client-secret"),
        "grant_type": "refresh_token", "refresh_token": token["refresh_token"]})
    r.raise_for_status()
    return _save(r.json(), token)


def access_token() -> str:
    """The token for API calls: OAuth when authorised, a personal API token (MONDAY_API_KEY) as local fallback."""
    if os.getenv("MONDAY_CLIENT_ID"):
        token = store().get()
        if not token:
            raise RuntimeError("Monday is not authorised yet: open /oauth/monday/start on the coordinator")
        if token.get("expires_at") and time.time() > token["expires_at"] and token.get("refresh_token"):
            token = refresh(token)
        return token["access_token"]
    return secret("monday-api-key")


def _b64url(data: bytes) -> str:
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode()


def verify_webhook(authorization: str | None, signing_secret: str, now: float | None = None) -> bool:
    """App webhooks carry a JWT (HS256) signed with the app's signing secret in the Authorization header."""
    if not authorization:
        return False
    token = authorization.removeprefix("Bearer ").strip()
    try:
        head, payload, sig = token.split(".")
        expected = _b64url(hmac.new(signing_secret.encode(), f"{head}.{payload}".encode(), hashlib.sha256).digest())
        if not hmac.compare_digest(expected, sig):
            return False
        claims = json.loads(base64.urlsafe_b64decode(payload + "=" * (-len(payload) % 4)))
    except (ValueError, json.JSONDecodeError):
        return False
    exp = claims.get("exp")
    return exp is None or (now or time.time()) < float(exp)
