# Testing (Python reference)

```bash
uv run ruff check .
uv run pytest -q          # 106 tests, about 10 seconds, no network
```

Everything runs offline: Monday, SharePoint, Slack, SearchWorks and the web are `FakeConnectors` (in memory, with
failure injection: `fail_uploads_containing`, `broken_threads`, `slack_down`); the LangGraph graph runs for real
with an in-memory checkpointer; the webhooks are tested over HTTP with FastAPI's `TestClient`.

| File | What it proves |
|---|---|
| `tests/test_graph.py` | The Coordinator end to end: the human waits, missing information, plan versions, compliance routes, delivery |
| `tests/test_quality.py` | The quality round ported from C# main: negation-aware replies, the agent marker, who may answer, webhook and OAuth auth, the jobs token, failures and retry, the assignment wait, compliance and privacy fixes, intake, safe SharePoint paths, the EXCO poll, the stale job |
| `tests/test_compliance.py` | Annexure A, the exclusion check, KYC (registration formats, fail-closed sanctions), contract type weighting, research, monitoring opt-in |
| `tests/test_spatial.py`, `tests/test_specialists.py` | Intake, spatial rules and buffers, DFFE, fact-check, the report |
| `tests/test_app.py`, `tests/test_tools.py` | Webhook signatures (Monday JWT, Slack), the EXCO approvers, the research tools, the model switch |

Where each requirement from the meetings is tested: [`traceability.md`](traceability.md).

## Conventions

- A test names the requirement (R-nnn) or the review finding it covers in a comment where it helps.
- No test calls a real service or a model (`FOUNDRY_RESOURCE` is emptied in the fixtures).

## Not covered by automated tests

Real calls to Monday, Graph, Slack, SearchWorks, Tavily, Foundry and Postgres; the 7 GB layer set; PyQGIS; the SAE
report template; DFFE patterns on a real report. These are checked in the first run against the tenant (see
`setup.md`).
