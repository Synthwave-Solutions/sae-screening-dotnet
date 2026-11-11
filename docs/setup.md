# Setup: from an empty resource group to the first screening

Everything is in code. What is left is settings and secrets, in this order.

## 1. Prerequisites (IT)

| What | Who | Where it goes |
|---|---|---|
| App registration + service principal, Graph `Sites.Selected` on the screening site | Kyle | `Screening:GraphTenantId`, `Screening:GraphClientId`; secret `graph-client-secret` |
| Monday OAuth app (exists): client id, client secret, signing secret | Kyle | `Screening:MondayClientId`; secrets `monday-client-secret`, `monday-signing-secret` |
| Board access for Geoff, then one-time authorisation by a person with board access: open `https://<api>/oauth/monday/start` | Gabby | the token store (Cosmos container `oauth-tokens`) |
| Slack app from `resources/board/slack-app-manifest.yaml`, installed, invited to the EXCO channel; Event Subscriptions URL `https://<api>/webhooks/slack` | Kyle | `Screening:SlackExcoChannelId`; secrets `slack-bot-token`, `slack-signing-secret` |
| Claude in Microsoft Foundry (US or Sweden Central, a subscription that allows it), or an Azure OpenAI deployment | Kyle | `Screening:LlmProvider`, `Screening:FoundryResource` or `Screening:AzureOpenAiEndpoint` and `Screening:AzureOpenAiDeployment` |
| Cosmos DB account with containers `checkpoints` (/sessionId), `screenings` (/id), `oauth-tokens` (/id); the identity gets data access | Geoff (Terraform) | `Screening:CheckpointStore=cosmos`, `Screening:CosmosEndpoint` |
| Azure Files share with the screening layers, mounted in the container app | Geoff | `Screening:LayersLocalPath` |
| A random jobs token (`openssl rand -hex 32`) | whoever deploys | secret `jobs-token` |
| Tavily key, after the governance review (ADR-56) | Kyle, Annelize | secret `tavily-api-key` |
| SearchWorks access after their sign-off; paths and auth from their documentation into `resources/board/searchworks.yaml` | SearchWorks contact, Kyle | `Screening:SearchWorksApiUrl`; secret `searchworks-api-key` |

## 2. Deploy

Build the image from `Dockerfile` (the pipeline in `azure-pipelines.yml` does test, build and roll out). The
container app needs the settings above as environment variables (`Screening__<Name>`), `Screening__KeyVaultUrl`,
and its managed identity with Key Vault Secrets User.

## 3. The board

```bash
dotnet run --project tools/Sae.Screening.BoardSetup                       # dry run
MONDAY_TOKEN=<token> dotnet run --project tools/Sae.Screening.BoardSetup -- --run
```

Put the board id in `Screening:MondayBoardId` and Rethabile's Monday user id in `Screening:XcoEscalationUserId`.
Add a webhook on the board for "item created" and "update posted" to `https://<api>/webhooks/monday`.

## 4. Scheduled jobs

Two Container Apps jobs call the API with `Authorization: Bearer <jobs-token>`:
`POST /jobs/exco-poll` every 10 minutes (fallback for Slack events) and `POST /jobs/monitoring` weekly.

## 5. Content the team owns

| File | Owner |
|---|---|
| Annexure A in SharePoint, path in `Screening:AnnexureAPath` | Rethabile (to confirm) |
| `resources/compliance/rules.yaml` | Rethabile with Gabby |
| `resources/spatial/layer_catalogue.yaml`, `resources/spatial/triggers.yaml` | Gabby |
| `resources/board/board.yaml` | Gabby |

## 6. Check

`GET /health`, then create a test item with a KML on the board and follow the comments.
