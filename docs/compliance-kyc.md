# Compliance & KYC agent

> Ported to C#: the logic lives in `src/Sae.Screening.Compliance`, the rules and prompts in `resources/compliance`. File names below refer to the Python reference where they differ.

Designed in working session 3 (10 November 2026). Decisions: ADR-26 to ADR-43 in [`adr/README.md`](adr/README.md).
Live design board: the Session 3 section, "Compliance & KYC agent".

## What it does

Runs right after the environmental representative approves the screening plan, before Spatial Analysis and
DFFE. Two separate checks: the exclusion check against Annexure A, and the KYC check on the client and its
parent company. It writes one check document, updates Monday, and on a flag brings the case to EXCO in Slack.

```
approved plan
  -> exclusion check (Annexure A, versioned)          specialists/compliance/agent.py exclusion_check
  -> KYC check, if needed                             agent.kyc_check
       SearchWorks report: THE KYC check (PDF in 04 Compliance, or the API after sign-off)   searchworks.py
       online research, supplementary: notes only (ADR-47)                                  research.py
  (exclusion check is helped by online research into what the company does, and by supplementary criteria
   such as the IFC exclusion list: service.research_activities, prompts/activities.md)
  -> verdict: CLEAR or FLAG, reasons, the issue       agent.run
  -> check document in 04 Compliance                 document.build
  -> Monday: note with the link, compliance_check link column
  FLAG:
  -> lane "Flagged (EXCO decision)", Rethabile tagged
  -> EXCO Slack channel: contract type, project, issue, the document      document.exco_message, connectors/slack.py
  -> wait (LangGraph interrupt)                       nodes/compliance_first.py xco_decision
       resumed by: a reply or a thumbs up in the thread (/webhooks/slack), a Monday comment,
       or the 10-minute polling job (/jobs/exco-poll)
  -> record the decision: Monday, the document, the thread                record_decision
  -> exception: continue to Spatial and DFFE | not compliant: Finished (not compliant)
```

## Files

| File | Role |
|---|---|
| `specialists/compliance/instructions.md` | System prompt for every model call of this agent |
| `specialists/compliance/prompts/*.md` | Task prompts: exclusion, SearchWorks report, online research, verdict |
| `specialists/compliance/rules.yaml` | Categories, contract type weighting, escalation, go-ahead, monitoring, privacy |
| `specialists/compliance/annexure.py` | Reads Annexure A (Word, PDF, text or YAML) into versioned criteria |
| `specialists/compliance/agent.py` | The checks and the verdict; deterministic status |
| `specialists/compliance/searchworks.py` | Reads the SearchWorks report into findings |
| `specialists/compliance/research.py` | Online research with sources |
| `specialists/compliance/document.py` | The check document, the decision log, the EXCO message |
| `specialists/compliance/privacy.py` | Redacts ID numbers, emails and phone numbers from anything that leaves the document |
| `specialists/compliance/service.py` | Wires the agent to SharePoint, SearchWorks and the model |
| `connectors/slack.py` | Slack Web API, request signing, thread lookup through message metadata |
| `coordinator/tools.py` | The agent's tools: web_search and web_extract (Tavily), sharepoint_search and sharepoint_read, searchworks_company_lookup |
| `coordinator/llm.py` `run_tools` | The tool-use loop, for Claude and for the Azure OpenAI fallback |
| `connectors/tavily.py`, `connectors/kyc.py`, `config/searchworks.yaml` | Tavily; SearchWorks searches (report, compliance screening, company lookup) |
| `coordinator/jobs/` | EXCO polling fallback, monitoring, SearchWorks alerts |
| `infra/slack-app-manifest.yaml` | The agent's Slack app |

## Without a model

The agent runs without Foundry configured (tests, local demo): Annexure A criteria need keywords to match, a
SearchWorks report is scanned for category terms and any hit is a flag "to be read by a person", there is no
online research, and the reasons are a template. Nothing is silently treated as clear.

## Open with the team

- When the KYC check may be skipped (`rules.yaml` `kyc.skip_when`).
- Who may give the okay in the EXCO thread (`EXCO_APPROVER_SLACK_IDS`).
- Funder specific exclusions on top of Annexure A.
- Trusted and ignored online sources (`rules.yaml` `kyc.online_research`).
- POPIA: lawful basis and retention for KYC on private individuals.
- SearchWorks: sign-off for the agent's access, the API, alerts on screened companies.
- Supplementary exclusion criteria (IFC list) in SharePoint: Gabby.
- A short user guide for EXCO: decide in the thread under the agent's message (ADR-54).
