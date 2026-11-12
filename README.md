# SAE Environmental Screening Agent

The Screening Coordinator and its specialists for Solar Africa Energy's environmental team, built with
Pétanque NXT. Source of truth for the design: the technical plan v1.1 (sessions 2 and 3) and the decision
log in [`docs/adr`](docs/adr/README.md).

**Status (10 November 2026, after session 3, checked against the full transcript):** the Coordinator graph runs end to end in memory, and the
Compliance & KYC agent is built to the session 3 design: Annexure A from SharePoint, the SearchWorks report,
online research through Foundry, a separate check document, the flagged lane with Rethabile tagged, the EXCO
channel in Slack, the decision logged with who, when and the grounds, the 10-minute polling fallback, opt-in
monitoring and POPIA redaction. Spatial carries the session 3 design: national and province layers, attribute
rules that set the risk, high-risk items as on-site checks, the findings document and Appendix B triggers.
Monday runs through the OAuth app; the model provider can fall back to Azure OpenAI. Monday, SharePoint, Slack, SearchWorks and PyQGIS are written against the real
APIs but not yet run against the client tenant: the prerequisites gate that. What is left is configuration:
see [`docs/setup.md`](docs/setup.md).

## This branch vs main (C#)

SAE's team works in C#, so the version SAE maintains is the C# repository's `main` branch (ADR-59): .NET 10,
Microsoft Agent Framework, NetTopologySuite, Cosmos DB. This repository (and the `python` branch of
`sae-screening-dotnet`) is the Python reference: LangGraph, PyQGIS, Postgres checkpoints. Both carry the same
design and the same quality round of 12 November 2026 (negation-aware replies, the `[Screening agent]` marker,
who may answer, the assignment wait, fail-closed webhooks, retry after a failure, the compliance and privacy
fixes). New behaviour lands on main first; the requirements and their tests are in
[`docs/requirements.md`](docs/requirements.md), [`docs/traceability.md`](docs/traceability.md) and
[`docs/testing.md`](docs/testing.md); running it is in [`docs/operations.md`](docs/operations.md) and the EXCO
side in [`docs/exco-guide.md`](docs/exco-guide.md).

## How this repository relates to Geoff's

Geoff has his own repository (in Solar Africa's environment) that deploys to the container app, with
infrastructure in Terraform in a separate repository. Agreed in session 3: Michael reviews Geoff's code and
amends it from the sessions. This repository is the worked reference: real code per node, connector and
specialist, tested end to end in memory, so each part can be compared and carried over. Where the two
differ (for example Postgres here versus Cosmos DB there, Bicep here versus Terraform there), Geoff's choices
for the platform stand; the logic, prompts and rules carry over.

## Quick start

```bash
uv sync --all-groups
uv run pytest -q                        # 53 tests: every graph path, compliance, spatial, Slack, OAuth, jobs
uv run python -m scripts.demo_run       # one test screening end to end, in memory
make board-dry-run                      # what the Monday board script will create
make run-coordinator                    # http://localhost:8000/health
```

## Layout

| Path | What it is |
|---|---|
| `coordinator/app.py` | FastAPI: `/webhooks/monday` starts and resumes screenings; `/webhooks/slack` takes EXCO's decision; `/jobs/*` |
| `coordinator/jobs/` | EXCO polling fallback, client monitoring, SearchWorks alerts |
| `coordinator/prompts/` | The Coordinator's plan prompt |
| `coordinator/graph/` | `state.py`, `builder.py`, `edges.py`, one file per node in `nodes/` |
| `coordinator/llm.py` | Claude through Microsoft Foundry: text, structured outputs, web search; managed identity |
| `coordinator/audit.py` | Per-node audit record |
| `coordinator/clients/connectors.py` | The contract with the connectors service, plus an in-memory fake |
| `connectors/` | FastAPI connectors service: Monday, SharePoint (Graph), Slack, SearchWorks, DFFE, PyQGIS |
| `specialists/compliance/` | The Compliance & KYC agent: instructions, prompts, rules, Annexure A, SearchWorks, research, document, privacy ([docs](docs/compliance-kyc.md)) |
| `specialists/spatial/` | `layer_catalogue.yaml` (14 layers named by Gabby, values to fill), reference runner |
| `specialists/intake_triage/` | Required fields per type, KML/KMZ/GeoJSON parsing, polygon and area checks, metric CRS |
| `specialists/dffe_interpreter/` | Reads the DFFE PDF: sensitivity per theme, specialist assessments, differences with the GIS buffers |
| `specialists/factcheck/` | Blocks findings without a source |
| `specialists/report/` | Word report with consolidation section and a proposed outcome for the rep |
| `specialists/spatial/qgis_runner.py` | Production runner: QGIS reads and reprojects the layers, shared logic judges them |
| `scripts/setup_monday_board.py` | Creates the new board from `config/board.yaml` |
| `scripts/generate_prompts.py` | Brain dump pipeline skeleton, in-tenant (ADR-21) |
| `infra/` | Bicep: Container Apps (2) and two scheduled jobs, ACR, Key Vault (RBAC), Log Analytics, identity, budget, optional Postgres; `main.bicepparam` holds every setting; `slack-app-manifest.yaml` |
| `Dockerfile`, `Dockerfile.connectors` | Coordinator image; connectors image on `qgis/qgis` (amd64, built in Azure DevOps) |
| `azure-pipelines.yml` | Azure DevOps: test, build to ACR, deploy, health check |

## Configuration

Only settings and secrets are left to fill, step by step in [`docs/setup.md`](docs/setup.md):

- **Settings** in `infra/main.bicepparam` (Azure) or `.env` (local, from `.env.example`).
- **Secrets** in Key Vault only: `monday-api-key`, `graph-client-secret`, `slack-bot-token`,
  `slack-signing-secret`, `jobs-token`, and `searchworks-api-key` once SearchWorks signs off.
- **The Slack app** from `infra/slack-app-manifest.yaml`.

The SharePoint site, the screenings path and the Annexure A path are configuration, because the metadata
migration will move them.

## What is decided in the sessions, not in code

Everything marked `[confirm]` in the code and config: required fields, Kanban lanes, SharePoint subfolders,
KYC skip rules, trusted online sources, EXCO approvers, monitoring frequency, the layer catalogue values, the Foundry token scope.

## Not yet run for real

| Path | Why | When |
|---|---|---|
| Monday and Graph calls | Need the Monday key and the app registration in Key Vault | After the prerequisites |
| Slack app and events | Needs IT to approve the app from the manifest | After the prerequisites |
| SearchWorks API | Needs SearchWorks' sign-off and documentation; the report-in-folder route works now | After the session with SearchWorks |
| Online research | Needs the Foundry deployment; the basic web search tool | After the prerequisites |
| Board script status labels | The create_column payload differs per Monday API version | Dry run, then a test workspace |
| PyQGIS runner and connectors image | `qgis/qgis` is amd64 only; built and run in Azure DevOps | Week of 17 November, with the confirmed catalogue |
| Postgres checkpointer and audit table | Entra token auth for psycopg still to wire; in memory until then (one replica) | Before scaling the Coordinator |
| Brain dump extraction | Model and region are brain dump decision 01 (Kyle and Geoff) | After session 3 |
| DFFE parser patterns | Drafted from the report structure; tune on the past screening's PDF | Session 4 |
| Map export | Needs an example map and the team's QGIS styles | After session 3 |

## Next

1. Import into Azure DevOps, deploy dev with `infra/main.bicep`, run against the tenant (F2 to F5).
2. Confirm the open compliance points (docs/compliance-kyc.md) and the layer catalogue; run the parallel test on the past screening.
3. Spatial Analysis design, DFFE Interpreter (session 4), Fact-Checker and Report Composer against the locked template.
