# SAE Environmental Screening Agent

The Screening Coordinator and its specialists for Solar Africa Energy's environmental team, built with
Pétanque NXT. Source of truth for the design: the technical plan v1.0 (3 November 2026) and the decision
log in [`docs/adr`](docs/adr/README.md).

**Status (10 November 2026):** complete scaffold. The Coordinator graph runs end to end in memory:
intake with polygon validation from the request KML, provisioning, the plan approval gate, the compliance
hard stop with the XCO decision, the Spatial model, DFFE for ground mount, fact-check, the Word report with a
proposed outcome, and delivery. All six specialists have working first versions; Compliance and Spatial carry
the drafts for session 3. The Monday, SharePoint and PyQGIS paths are written against the real APIs but not
yet run against the client tenant: the two prerequisites gate that (ADR-20).

## Quick start

```bash
uv sync --all-groups
uv run pytest -q                        # 24 tests: every graph path, all specialists, webhook, board plan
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
| `specialists/intake_triage/` | Required fields per type, KML/KMZ/GeoJSON parsing, polygon and area checks, metric CRS |
| `specialists/dffe_interpreter/` | Reads the DFFE PDF: sensitivity per theme, specialist assessments, differences with the GIS buffers |
| `specialists/factcheck/` | Blocks findings without a source |
| `specialists/report/` | Word report with consolidation section and a proposed outcome for the rep |
| `specialists/spatial/qgis_runner.py` | Production runner: QGIS reads and reprojects the layers, shared logic judges them |
| `scripts/setup_monday_board.py` | Creates the new board from `config/board.yaml` |
| `scripts/generate_prompts.py` | Brain dump pipeline skeleton, in-tenant (ADR-21) |
| `infra/` | Bicep: Container Apps (2), ACR, Key Vault (RBAC), Log Analytics, identity, budget, optional Postgres |
| `Dockerfile`, `Dockerfile.connectors` | Coordinator image; connectors image on `qgis/qgis` (amd64, built in Azure DevOps) |
| `azure-pipelines.yml` | Azure DevOps: test, build to ACR, deploy, health check |

## Configuration

Copy `.env.example` to `.env` for local runs. In Azure, secrets live in Key Vault only:
`monday-api-key` and `graph-client-secret`. The SharePoint site and screenings path are configuration,
because the metadata migration will move them.

## What is decided in the sessions, not in code

Everything marked `[confirm]` in the code and config: required fields, Kanban lanes, SharePoint subfolders,
compliance rules and list versions, the layer catalogue values, the comment keywords, the Foundry token scope.

## Not yet run for real

| Path | Why | When |
|---|---|---|
| Monday and Graph calls | Need the Monday key and the app registration in Key Vault | After the prerequisites |
| Board script status labels | The create_column payload differs per Monday API version | Dry run, then a test workspace |
| PyQGIS runner and connectors image | `qgis/qgis` is amd64 only; built and run in Azure DevOps | Week of 17 November, with the confirmed catalogue |
| Postgres checkpointer and audit table | Entra token auth for psycopg still to wire; in memory until then (one replica) | Before scaling the Coordinator |
| Brain dump extraction | Model and region are brain dump decision 01 (Kyle and Geoff) | After session 3 |
| DFFE parser patterns | Drafted from the report structure; tune on the past screening's PDF | Session 4 |
| Map export | Needs an example map and the team's QGIS styles | After session 3 |

## Next

1. Import into Azure DevOps, deploy dev with `infra/main.bicep`, run against the tenant (F2 to F5).
2. Confirm the Compliance rules and the layer catalogue from session 3; run the parallel test on the past screening.
3. DFFE Interpreter design (session 4), Fact-Checker and Report Composer against the locked template (session 5).
