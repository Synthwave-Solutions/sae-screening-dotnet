# SAE Environmental Screening Agent (C#)

## Start here for DFFE

The DFFE integration screens a South African site polygon against the government’s environmental sensitivity layers. The **dffe-v1.5** release contains the C# client, command-line tool and technical plan. For reproducible builds, use that tag in the commands below.

| Task | Guide |
| --- | --- |
| Screen a site and inspect its ratings | [Run the DFFE tool](docs/dffe-integration.md#run-the-tool) |
| Use the client inside your own .NET application | [Install the library and run a screening](docs/dffe-integration.md#install-the-library) |
| Deploy the CLI or the full screening API | [Deployment and verification](docs/dffe-deployment.md) |
| Download the source, NuGet package or technical plan | [DFFE v1.5 release](https://github.com/Synthwave-Solutions/sae-screening-dotnet/releases/tag/dffe-v1.5) |


The Screening Coordinator and its specialists for Solar Africa Energy's environmental team, built with Pétanque
NXT. C# on .NET 10 with Microsoft Agent Framework, so Solar Africa's own team can maintain it (ADR-59).

Design: the technical plan v1.5 (sessions 2 to 4, C#, the DFFE backend), the live design board, and the decision log in
[`docs/adr`](docs/adr/README.md). The Python repository `sae-screening` is the design reference this was ported from.

**Status (12 November 2026, after the quality check):** the whole flow runs end to end in memory and is tested
(185 tests, mapped to the 155 requirements from the meetings in [`docs/traceability.md`](docs/traceability.md)):
intake with the site polygon (a point for a rooftop), the wait for the environmental rep's assignment, the
SharePoint folder, the plan and its approval, Compliance & KYC with the EXCO decision in Slack,
Spatial Analysis, DFFE, the fact-check, the report and delivery, plus the webhooks, the EXCO polling job, monitoring
and the SearchWorks alerts. Monday, SharePoint, Slack, SearchWorks, Tavily, Foundry and Cosmos are written against
the real APIs but not yet run against Solar Africa's tenant: the prerequisites gate that. What is left is
configuration (see [`docs/setup.md`](docs/setup.md)).

**Start here:** [`docs/build-notes.md`](docs/build-notes.md), the points to watch when you build this in your own repository.

## Quick start

```bash
dotnet test Sae.Screening.sln                                  # 185 tests
ASPNETCORE_ENVIRONMENT=Development dotnet run --project src/Sae.Screening.Api --no-launch-profile
curl localhost:5000/health                                     # demo mode: in-memory Monday, SharePoint, Slack
dotnet run --project tools/Sae.Screening.BoardSetup            # dry run of the Monday board
```

## Projects

| Project | What it is |
|---|---|
| `src/Sae.Screening.Core` | Shared: settings, the screening state, lanes, the comment and reply rules, POPIA redaction, the ports (Monday, SharePoint, Slack, SearchWorks, web), the model interface over `IChatClient`, Word and text helpers, an in-memory world for tests and demos |
| `src/Sae.Screening.Workflow` | The Coordinator as a Microsoft Agent Framework workflow: one executor per step, request ports for the three human waits, checkpoints (files or Cosmos DB), the runner that starts and resumes screenings |
| `src/Sae.Screening.Compliance` | Compliance & KYC: Annexure A, SearchWorks, supplementary research with tools, the verdict, the check document, the EXCO message |
| `src/Sae.Screening.Spatial` | Intake & Triage (KML, KMZ, shapefile), Spatial Analysis (NetTopologySuite, province, buffers, attribute risk), the findings document, DFFE Interpreter, Fact-Checker, Report Composer |
| `src/Sae.Screening.Dffe` | Client for the DFFE screening tool backend (public ArcGIS services): rating per theme for a site, EMFs, development zones, data version, layer extract and export. Packable as NuGet `Sae.Screening.Dffe`. See `docs/dffe-backend.md` |
| `src/Sae.Screening.Connectors` | The real clients: Monday (GraphQL and OAuth), SharePoint (Graph), Slack, SearchWorks, Tavily, Key Vault, the model factory (Foundry Claude or Azure OpenAI) |
| `src/Sae.Screening.Api` | ASP.NET Core: the Monday and Slack webhooks, Monday OAuth, the jobs, the screening status |
| `tools/Sae.Screening.DffeCli` | `dffe`: screen a site, list EMFs, check the data version, extract or export layers from the command line |
| `tools/Sae.Screening.BoardSetup` | Creates the Monday board from `resources/board/board.yaml` |
| `resources/` | Owned by the team, copied next to the binaries: compliance rules and prompts, the layer catalogue and Appendix B triggers, intake requirements, the DFFE theme map, the board, the SearchWorks searches, the Slack app manifest |
| `tests/` | One test project per area plus the end-to-end workflow and API tests |

## The Coordinator workflow

```
begin -> intake_check --missing--> request_info -> [missing_info] -> info_received -> intake_check
               |complete
               v
assign --unassigned--> await_assignment -> [assignment] -> assignment_received -> assign
   |assigned (the environmental rep is put on the item in the daily huddle)
   v
provision -> plan -> request_approval -> [plan_approval] -> plan_decision --changes--> plan
                                                                            |approved
                                                                            v
compliance_first --flag--> xco_wait -> [xco_decision] -> record_decision --not_compliant--> close_not_compliant
       |clear                                                  |exception
       v                                                       v
delegate (spatial, DFFE) <-------------------------------------+
   -> compose (fact-check, report) -> deliver
```

Who may answer: the plan only the environmental rep; an EXCO decision in the Slack thread (approvers in
`Screening:ExcoApproverSlackIds`) or on the item by Rethabile and `Screening:MondayExcoApproverIds`. The agent's own
comments carry the marker `[Screening agent]` and are never read as answers.

`[x]` is a request port: the run pauses, the state is checkpointed, and the run ends. When a person answers (a
Monday comment, a reply in the EXCO Slack thread, or the polling job), the runner resumes from the latest
checkpoint and sends the answer. Side effects sit in the step before each wait, so a resume never repeats them.

## From the Python reference

| Python | C# |
|---|---|
| LangGraph `StateGraph`, `interrupt`, `Command(resume=...)` | Agent Framework `WorkflowBuilder`, `RequestPort`, `StreamingRun.SendResponseAsync` |
| LangGraph checkpointer (memory, Postgres) | `CheckpointManager` with `FileSystemJsonCheckpointStore` or `CosmosCheckpointStore` |
| `anthropic.AnthropicFoundry`, `messages.parse`, tool loop | `Anthropic.Foundry` as `IChatClient`, `GetResponseAsync<T>`, `FunctionInvokingChatClient` |
| shapely, pyproj, PyQGIS | NetTopologySuite, ProjNet, NetTopologySuite.IO.Esri.Shapefile |
| python-docx, pypdf | DocumentFormat.OpenXml, PdfPig |
| FastAPI | ASP.NET Core minimal APIs |
| Bicep | Terraform in Solar Africa's infrastructure repository (ADR-46): settings and secrets below |

## Configuration

Settings in `appsettings.json` under `Screening` (or environment variables such as `Screening__MondayBoardId`).
Secrets in Key Vault only, read with the managed identity: `monday-client-secret`, `monday-signing-secret`,
`graph-client-secret`, `slack-bot-token`, `slack-signing-secret`, `jobs-token`, `tavily-api-key`, and
`searchworks-api-key` once SearchWorks signs off. Step by step: [`docs/setup.md`](docs/setup.md).

## Documentation

| File | For |
|---|---|
| [`docs/setup.md`](docs/setup.md) | Settings, secrets, prerequisites, first run |
| [`docs/operations.md`](docs/operations.md) | Running it: statuses, retries, reminders, common situations |
| [`docs/exco-guide.md`](docs/exco-guide.md) | EXCO: deciding a compliance flag in the Slack thread |
| [`docs/testing.md`](docs/testing.md) | The test suites and what they prove |
| [`docs/requirements.md`](docs/requirements.md), [`docs/traceability.md`](docs/traceability.md) | The 155 requirements from the meetings and where each is tested |
| [`docs/user-stories.md`](docs/user-stories.md) | Jobs to be done, user stories and flowcharts per agent ([`docs/diagrams`](docs/diagrams)) |
| [`docs/compliance-kyc.md`](docs/compliance-kyc.md), [`docs/spatial.md`](docs/spatial.md) | The two specialists designed in session 3 |
| [`docs/adr/README.md`](docs/adr/README.md) | The decision log, ADR-01 to ADR-66 |

## Not yet run for real

| Path | Why | When |
|---|---|---|
| Monday, SharePoint, Slack calls | Need the OAuth authorisation, the app registration and the Slack app | After the prerequisites |
| Claude through Foundry | Region (US or Sweden Central) and subscription; Azure OpenAI is the fallback | When Kyle has the deployment |
| SearchWorks | Paths and auth in `resources/board/searchworks.yaml` are placeholders until their documentation | After SearchWorks signs off |
| Cosmos DB stores | Need the account and the three containers | With the Terraform resources |
| Large layers | `ShapefileLayerSource` reads whole files; the 7 GB set needs a spatial index | Before the first real spatial run |
| SharePoint uploads over 4 MB | Need a Graph upload session | When a large file appears |
| DFFE patterns | Drafted; tune on a real DFFE report | Session 4 |
