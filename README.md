# SAE Environmental Screening Agent

The Screening Coordinator and its specialists for Solar Africa Energy's environmental team, built with
Pétanque NXT. Source of truth for the design: the technical plan v1.0 (3 November 2026) and the decision
log in [`docs/adr`](docs/adr/README.md).

**Status (10 November 2026):** scaffold. The Coordinator graph runs end to end in memory with both human
approval gates and the compliance hard stop. Compliance and Spatial have draft rules and tested logic;
the other specialists are stubs. Monday and SharePoint connectors are written against the real APIs but
not yet run against the client tenant (the two prerequisites gate that, ADR-20).

## Quick start

```bash
uv sync --all-groups
uv run pytest -q                        # 18 tests: graph paths, compliance, spatial, webhook
uv run python -m scripts.demo_run       # one test screening end to end, in memory
make board-dry-run                      # what the Monday board script will create
make run-coordinator                    # http://localhost:8000/health
```

## Layout

| Path | What it is |
|---|---|
| `coordinator/app.py` | FastAPI: `/webhooks/monday` starts a screening on a new item and resumes it on a comment |
| `coordinator/graph/` | `state.py`, `builder.py`, `edges.py`, one file per node in `nodes/` |
| `coordinator/llm.py` | Claude through Azure AI Foundry, managed identity, model from config |
| `coordinator/audit.py` | Per-node audit record |
| `coordinator/clients/connectors.py` | The contract with the connectors service, plus an in-memory fake |
| `connectors/` | FastAPI connectors service: Monday, SharePoint (Graph), KYC, DFFE, PyQGIS |
| `specialists/compliance/` | `rules.yaml` (draft), instructions, deterministic agent |
| `specialists/spatial/` | `layer_catalogue.yaml` (14 layers named by Gabby, values to fill), reference runner |
| `specialists/*` | DFFE Interpreter, Intake & Triage, Fact-Checker, Report Composer: stubs |
| `scripts/setup_monday_board.py` | Creates the new board from `config/board.yaml` |
| `scripts/generate_prompts.py` | Brain dump pipeline skeleton, in-tenant (ADR-21) |
| `infra/` | Bicep: Container Apps (2), ACR, Key Vault (RBAC), Log Analytics, identity, budget |
| `azure-pipelines.yml` | Azure DevOps: test, build to ACR, deploy, health check |

## Configuration

Copy `.env.example` to `.env` for local runs. In Azure, secrets live in Key Vault only:
`monday-api-key` and `graph-client-secret`. The SharePoint site and screenings path are configuration,
because the metadata migration will move them.

## What is decided in the sessions, not in code

Everything marked `[confirm]` in the code and config: required fields, Kanban lanes, SharePoint subfolders,
compliance rules and list versions, the layer catalogue values, the comment keywords, the Foundry token scope.

## Next

1. Run against the tenant once the app registration and the Monday key are in Key Vault (F2 to F5).
2. Postgres checkpointer before scaling the Coordinator past one replica.
3. PyQGIS runner on the confirmed catalogue (week of 17 November).
4. DFFE Interpreter design (session 4), Fact-Checker and Report Composer (session 5).
