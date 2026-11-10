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
| ADR-30 | CK-D05 | Evidence: the SearchWorks report plus online research | accepted | Web search through Foundry (basic tool); every finding keeps its URL and date |
| ADR-31 | CK-D06 | A structured verdict: clear with why, or flag with the basis of every finding | accepted | Deterministic status, model-written reasons behind it |
| ADR-32 | CK-D07 | A separate Compliance and KYC check document, annexed, in 04 Compliance | accepted | The screening report links it and does not copy findings |
| ADR-33 | CK-D08 | A flag goes to Monday (flagged lane, Rethabile tagged) and to the EXCO Slack channel with the document | accepted | Slack app is a third prerequisite next to the app registration and the Monday key |
| ADR-34 | CK-D09 | The EXCO message gives contract type, a brief project description and the issue | accepted | Fixed template in `document.exco_message` |
| ADR-35 | CK-D10 | Any sign of an okay is enough; no ask-back for grounds; the decision is logged with who, when and grounds when given | accepted | Keyword rules in `commands.parse_exco`; Slack events plus a 10-minute polling fallback |
| ADR-36 | CK-D11 | A no from EXCO moves the item to Finished (not compliant) | accepted | Last lane on the board |
| ADR-37 | CK-D12 | Contract type weighs in: under a PPA legal and reliability concerns are flags, under an outright purchase notes | proposed | `contract_type` becomes a fixed choice on the board |
| ADR-38 | CK-D13 | The agent has its own SearchWorks and Slack access; no personal logins | proposed | Secrets in Key Vault |
| ADR-39 | CK-D14 | Monitoring is opt-in per item and stops when the proposal is lost | proposed | `monitor_client` and `proposal_status` on the board; a scheduled job |
| ADR-40 | CK-D15 | Personal data stays in the check document, never in Monday, Slack or logs | proposed | `privacy.redact` on everything that leaves the agent; lawful basis and retention to confirm (POPIA) |
| ADR-41 | CK-D16 | KYC data stops with this agent | accepted | The graph state holds the verdict and counts only |
| ADR-42 | CK-D17 | The models run in Solar Africa's Azure (Claude through Microsoft Foundry); a SearchWorks link only after SearchWorks signs off | proposed | Until then the rep drops the SearchWorks PDF in 04 Compliance |
| ADR-43 | CK-D18 | Sales tells the customer that automated background checks are run | accepted | A line in the sales process, not in code |
