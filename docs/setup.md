# Setup: from empty subscription to the first screening

Everything is in code. What is left is filling in settings and secrets, in this order.

## 1. Prerequisites (IT)

| What | Who | Where it goes |
|---|---|---|
| App registration + service principal, Graph `Sites.Selected` granted on the screening site | Kyle | `graphTenantId`, `graphClientId` in `infra/main.bicepparam`; secret `graph-client-secret` in Key Vault |
| Monday OAuth app (done by Kyle): client id, client secret, signing secret | Kyle | `MONDAY_CLIENT_ID` setting; secrets `monday-client-secret`, `monday-signing-secret` |
| Access to the screening board for Geoff, then a one-time authorisation by a person with board access: open `https://<coordinator>/oauth/monday/start` | Gabby | the token store (Postgres) |
| Slack app from `infra/slack-app-manifest.yaml`, installed, invited to the EXCO channel | Kyle | secrets `slack-bot-token`, `slack-signing-secret`; `slackExcoChannelId` |
| Claude Sonnet 5.5 in Microsoft Foundry: a region that offers it (US or Sweden Central) and a subscription that allows it; or an Azure OpenAI deployment as the fallback (`LLM_PROVIDER=azure_openai`) | Kyle | `foundryResource`, or `AZURE_OPENAI_*` |
| A random jobs token (`openssl rand -hex 32`) | whoever deploys | secret `jobs-token` |
| SearchWorks API access, after SearchWorks signs off (ADR-42); paths and auth from their documentation into `config/searchworks.yaml` | SearchWorks contact, Kyle | `searchworksApiUrl`; secret `searchworks-api-key` |
| Tavily API key for web research, after the governance review (ADR-56) | Kyle, Annelize | secret `tavily-api-key` |
| The SharePoint knowledge folders the agents may read (Annexure A, IFC criteria, method notes) | Gabby | `sharepointResearchPaths` |

## 2. Deploy

Solar Africa runs its infrastructure with Terraform in a separate repository (ADR-46). The Bicep in `infra/`
is a reference for the resources and settings; carry the same settings and secret names into Terraform.

```bash
az deployment group create -g <rg> -f infra/main.bicep -p infra/main.bicepparam
```

Then put the secrets above in the Key Vault the deployment created (`<prefix>-<env>-kv`). The pipeline
(`azure-pipelines.yml`) builds both images and rolls out the apps.

## 3. The board

```bash
make board-dry-run                                   # what will be created
uv run python -m scripts.setup_monday_board          # creates the board from config/board.yaml
```

Put the board id in `mondayBoardId`, and Rethabile's Monday user id in `xcoEscalationUserId`. In Monday, add a
webhook on the board for "item created" and "update posted" to `https://<coordinator>/webhooks/monday`.

## 4. Slack

Set the Event Subscriptions request URL of the Slack app to `https://<coordinator>/webhooks/slack`.
Optionally list the Slack user ids allowed to decide in `excoApproverSlackIds`.

## 5. Content the team owns

| File or setting | Owner |
|---|---|
| Annexure A in SharePoint, path in `annexureAPath` | Rethabile (to confirm) |
| `specialists/compliance/rules.yaml`: KYC skip rules, trusted sources, monitoring frequency | Rethabile with Gabby |
| `specialists/spatial/layer_catalogue.yaml`: buffers and rules per layer | Gabby |
| `config/board.yaml`: lanes and fields | Gabby |

## 6. Check

```bash
curl https://<coordinator>/health
```

Create a test item on the board with a KML and watch the comments: plan, approval, compliance, report.
