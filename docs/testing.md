# Testing

```bash
dotnet test Sae.Screening.sln          # 185 tests, about 10 seconds, no network
```

Everything runs offline: Monday, SharePoint, Slack, SearchWorks and the web are an in-memory world
(`Core.Testing.FakeWorld`); the workflow runs for real on Microsoft Agent Framework with file checkpoints in a temp
folder; external HTTP clients are tested against a fake HTTP handler; the webhooks are tested over real HTTP with
`WebApplicationFactory`.

| Project | What it proves |
|---|---|
| `tests/Sae.Screening.Tests` | The whole Coordinator end to end (every route, the three human waits, resume after a restart, retry after a failure), the webhooks and jobs, authentication over HTTP, the requirements that span several steps, and the regression tests for the independent review |
| `tests/Sae.Screening.Compliance.Tests` | Annexure A, the exclusion check, KYC (registration formats, names, fail-closed sanctions), contract type weighting, supplementary research, the check document, POPIA |
| `tests/Sae.Screening.Spatial.Tests` | Intake (KML, KMZ, shapefile, points, broken polygons, area in UTM), the spatial model (province, buffers, attribute risk), the findings document, DFFE, fact-check, the report |
| `tests/Sae.Screening.Connectors.Tests` | Monday (GraphQL, OAuth, webhook JWT), SharePoint (folder guard), Slack (signing, metadata), SearchWorks (configured searches), Tavily, the model factory |

Where each requirement from the meetings is tested: [`traceability.md`](traceability.md).

## Conventions

- A test names the requirement (R-nnn) or the review finding it covers in a comment.
- A privacy test must look at real data: the checkpoint test asserts files were written before asserting what is
  not in them (the checkpoint files end in `%2Ejson`).
- No test calls a real service or a model. Model behaviour is tested with a stand-in that returns fixed answers.

## Not covered by automated tests

Real calls to Monday, Graph, Slack, SearchWorks, Tavily, Foundry and Cosmos DB; the 7 GB layer set; the SAE report
template; DFFE patterns on a real report. These are checked in the first run against the tenant (see `setup.md`).
