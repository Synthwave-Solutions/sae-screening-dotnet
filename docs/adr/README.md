# Architecture decision records

The decision log from working session 2 (3 November 2026), as shared in the technical plan v1.0 Appendix A.
New decisions from later sessions are appended here with the next number. Status: accepted unless marked open.

| ADR | Decision | Status | Consequence |
|

## Proposed in session 3 (10 November 2026), to confirm in the room

| ADR | Decision | Status | Consequence |
|---|---|---|---|
| ADR-22 | The layer catalogue is the Spatial agent's system instruction | proposed | The agent applies buffers and rules from the catalogue, never chooses them; Gabby owns the catalogue |
| ADR-23 | A KYC name match without a matching registration number is a note | proposed | Fewer false hard stops; XCO only sees confirmed hits |
| ADR-24 | Acceptance by parallel run on the past screening | proposed | The agent must find every hit the team's own screening found before it touches a live screening |
| ADR-25 | One repository, one image, two container apps | proposed | Coordinator with external ingress for the webhook; connectors internal only |

## Decided in session 3 (10 November 2026): Compliance & KYC

Captured live on the design board. CK numbers are the board's; ADR numbers continue the log.
"Proposed" means discussed and leaning one way, still to confirm with the named owner.

| ADR | CK | Decision | Status | Consequence |
|---|---|---|---|---|
| ADR-26 | CK-D01 | Two separate checks: exclusion and KYC | accepted | Two sections in the check document, two kinds of finding |
| ADR-27 | CK-D02 | Annexure A in the SharePoint folder is the exclusion list, for both screenings | accepted | Read from `ANNEXURE_A_PATH`, versioned by content hash on every check |
| ADR-28 | CK-D03 | Any single Annexure A hit is a flag; EXCO decides, never an automatic no-go | accepted | No scoring; Solar Africa keeps the discretion to accept the risk |
| ADR-29 | CK-D04 | KYC covers reputational risk: sanctions, embargoes, legal, social, environmental, ESG, reliability | accepted | Seven categories in `rules.yaml` |
| ADR-30 | CK-D05 | Evidence: the SearchWorks report is the KYC check; online research is supplementary (see ADR-47) | accepted | Web search through Foundry (basic tool); every finding keeps its URL and date |
| ADR-31 | CK-D06 | A structured verdict: clear with why, or flag with the basis of every finding | accepted | Deterministic status, model-written reasons behind it |
| ADR-32 | CK-D07 | A separate Compliance and KYC check document, annexed, in 04 Compliance | accepted | The screening report links it and does not copy findings |
| ADR-33 | CK-D08 | A flag goes to Monday (flagged lane, Rethabile tagged) and to the EXCO Slack channel with the document | accepted | Slack app is a third prerequisite next to the app registration and the Monday key |
| ADR-34 | CK-D09 | The EXCO message gives contract type, a brief project description and the issue | accepted | Fixed template in `document.exco_message` |
| ADR-35 | CK-D10 | Any sign of an okay is enough; no ask-back for grounds; the decision is logged with who, when and grounds when given | accepted | Keyword rules in `commands.parse_exco`; Slack events plus a 10-minute polling fallback |
| ADR-36 | CK-D11 | A no from EXCO moves the item to Finished (not compliant) | accepted | Last lane on the board |
| ADR-37 | CK-D12 | Contract type weighs in: under a PPA legal and reliability concerns are flags, under an outright purchase notes | proposed | `contract_type` becomes a fixed choice on the board |
| ADR-38 | CK-D13 | The agent has its own SearchWorks and Slack access; no personal logins | proposed | Secrets in Key Vault |
| ADR-39 | CK-D14 | Monitoring is opt-in per item, weekly, and stops when the proposal is lost | accepted | `monitor_client` and `proposal_status` on the board; a weekly job |
| ADR-40 | CK-D15 | Personal data stays in the check document, never in Monday, Slack or logs | proposed | `privacy.redact` on everything that leaves the agent; lawful basis and retention to confirm (POPIA) |
| ADR-41 | CK-D16 | KYC data stops with this agent | accepted | The graph state holds the verdict and counts only |
| ADR-42 | CK-D17 | The models run in Solar Africa's Azure (Claude through Microsoft Foundry); a SearchWorks link only after SearchWorks signs off | proposed | Until then the rep drops the SearchWorks PDF in 04 Compliance |
| ADR-43 | CK-D18 | Sales tells the customer that automated background checks are run | accepted | A line in the sales process, not in code |

## From the full session 3 transcript (Fireflies, 10 November 2026)

| ADR | Decision | Status | Consequence |
|---|---|---|---|
| ADR-44 | Monday through an OAuth app, not an API key: client id, client secret and signing secret in Key Vault; authorised once by a person with access to the board (Gabby) | accepted | `/oauth/monday/start` on the coordinator; token store with refresh; webhook JWT verified with the signing secret |
| ADR-45 | Claude through Foundry needs a region that offers it (US, Sweden Central) and a subscription that allows it; Azure OpenAI is the fallback until then | proposed | `LLM_PROVIDER`; the fallback has no web search, so online research is off |
| ADR-46 | Solar Africa's infrastructure is Terraform, in a separate repository | accepted | The Bicep here is reference only; the settings and secrets lists still apply |
| ADR-47 | SearchWorks is the KYC check; online research is supplementary: it clarifies whether an exclusion criterion applies (what the company does) and adds notes, never a KYC flag | accepted | `kyc.online_research.can_flag: false`, `clarify_exclusions: true`; IFC criteria as supplementary knowledge |
| ADR-48 | A sanctions or KYC stop by EXCO ends the screening; spatial findings never stop it | accepted | The report is always produced for spatial, even when negative |
| ADR-49 | Spatial: overlap and buffer per layer, national plus province layers, the attribute decides the risk (for example CBA high, degraded negligible) | accepted | `scope`, `province`, `attribute_rules` in the catalogue; Gabby supplies a table and a recording |
| ADR-50 | A high-risk spatial item is the focus of an on-site investigation, not a no-go | accepted | `on_site_check` per finding; the report advises a fatal flaw assessment where needed |
| ADR-51 | Spatial findings feed the screening checklist and Appendix B (trigger lists for environmental approvals) | accepted | `triggers.yaml`, owned by Gabby |
| ADR-52 | Imagery checks (is the wetland a dam, is the building older than 60 years) are nice to have, later | accepted | Backlog, not in the first version |
| ADR-53 | Layers change over time: the first version is programmed, a settings screen comes later | accepted | The catalogue is the single place to change; Gabby's QGIS model export is an option to compare |
| ADR-54 | EXCO decides only in the thread under the agent's message; it may take days; the agent reads nothing else | accepted | A short user guide for EXCO: answer in the thread, not as a new message |
| ADR-55 | The first phase is a gateway: the agent takes on part of the work (about 60%) and the rest stays human, then add on | accepted | Must-haves first, as in the design board priorities |

## Research tools (after session 3)

| ADR | Decision | Status | Consequence |
|---|---|---|---|
| ADR-56 | Web research through Tavily, as tools the agent calls (web_search, web_extract), for any model provider | proposed | Tavily is outside the tenant: queries carry company names and activities, never personal data (redacted, and no online research on private individuals). Governance review with Annelize before it goes live |
| ADR-57 | The agents can search and read Solar Africa's SharePoint, limited to the screenings and named knowledge folders | accepted | `SHAREPOINT_RESEARCH_PATHS`; Annexure A, the IFC criteria and method notes become usable context |
| ADR-58 | SearchWorks integrated through configured searches (KYC report, compliance screening, company lookup) | proposed | Paths and auth from SearchWorks' documentation into `config/searchworks.yaml`; nothing runs before their sign-off |

## Platform (11 November 2026)

| ADR | Decision | Status | Consequence |
|---|---|---|---|
| ADR-59 | The agents are built in C#, not Python: Solar Africa's team works in C# and must be able to maintain them | accepted | This repository; the Python repository becomes the design reference |
| ADR-60 | Microsoft Agent Framework replaces LangGraph: the Coordinator is a workflow of executors, the human waits are request ports, the state is checkpointed | accepted | A screening can wait days; it resumes from the latest checkpoint after a restart or redeploy |
| ADR-61 | NetTopologySuite (with ProjNet for the metric projection) replaces QGIS for the spatial model | accepted | One image, no QGIS dependency; shapefiles are read directly; large layers need a spatial index |
| ADR-62 | The model is reached through Microsoft.Extensions.AI IChatClient: Claude through Foundry, or Azure OpenAI | accepted | Switching provider is configuration (`Screening:LlmProvider`) |
| ADR-63 | Checkpoints and the screening index live in Cosmos DB in Azure, files locally | accepted | Containers: checkpoints (partition /sessionId), screenings (/id), oauth-tokens (/id) |

## Quality check (12 November 2026)

| ADR | Decision | Status | Consequence |
|---|---|---|---|
| ADR-64 | A KYC hit with a different registration number is another company (a note); a sanctions or embargo hit without a registration number fails closed (a flag "to confirm"); an unmatched name is never dropped | proposed | Replaces ADR-23 for missing numbers; confirm with Rethabile |
| ADR-65 | The screening waits for a person to assign the environmental rep (daily huddle) before the folder and the plan | accepted | Meetings C-14; a column change on the item resumes it |
| ADR-66 | Only the right person can answer: the plan by the environmental rep, an EXCO decision by the named approvers; the agent's own comments are never answers | accepted | `[Screening agent]` marker on every comment |
