# Jobs to be done, user stories and flowcharts

The product side of the screening agent, per agent: what job it does, the user stories behind it, and how it flows.
Agreed in working sessions 2 (Coordinator) and 3 (Compliance & KYC, Spatial Analysis), and reconciled with every
screening meeting in [`requirements.md`](requirements.md). Where a story changed later, the latest decision is shown
(conflicts C-06 and C-14). The requirements these stories led to, and the code and tests that cover each: [`traceability.md`](traceability.md).

Status: **agreed** in a session, **capturing** while details are still being collected, **open** for a decision
the team still has to make. Priority: must, should, nice.

The diagrams are PNG files in [`diagrams/`](diagrams/), rendered from the Mermaid sources next to them
(`npx @mermaid-js/mermaid-cli -i x.mmd -o x.png`). GitHub and Azure DevOps also render the Mermaid blocks below.

## Contents

1. [The whole process](#1-the-whole-process)
2. [Screening Coordinator](#2-screening-coordinator)
3. [Compliance & KYC agent](#3-compliance--kyc-agent)
4. [Spatial Analysis agent](#4-spatial-analysis-agent)
5. [Architecture](#5-architecture)

## 1. The whole process

![To-be process, part 1: from intake to the approved plan](diagrams/process-1-intake-to-plan.png)

<details><summary>Mermaid source</summary>

```mermaid
flowchart TD
  A[Requesting department fills the Monday intake form] --> B[Item lands on the screening board]
  B --> C[Intake check: site ID, site geometry, project type, contract type, reps]
  C --> Q{Complete?}
  Q -- Missing or wrong --> Q1[Agent tags the sales or engineering rep on the item, cc the env rep]
  Q1 -. reply on the item .-> C
  Q -- Yes --> H[Daily huddle: a person assigns the environmental rep]
  H --> F[Agent creates the SharePoint folder: site name and site ID, subfolders, screening form]
  F --> PLAN[Agent writes the screening plan as a Word document]
  PLAN --> REV{Env rep review}
  REV -- Edits in place, asks for changes --> PLAN
  REV -- Go-ahead --> N([Part 2: Compliance and KYC])
  class A,B,C,Q1,F,PLAN proc;
  class Q,REV dec;
  class H wait;
  class N term;
  classDef proc fill:#eef3f8,stroke:#0071B5,stroke-width:1.5px,color:#26323c;
  classDef dec fill:#ffffff,stroke:#C82012,stroke-width:1.5px,color:#26323c;
  classDef gate fill:#fdecea,stroke:#C82012,stroke-width:1.2px,color:#C82012;
  classDef wait fill:#fff6e0,stroke:#9a6b00,stroke-width:1.5px,color:#7a5500;
  classDef term fill:#0071B5,stroke:#0071B5,color:#ffffff;
  classDef later fill:#f4f6f8,stroke:#9aa7b2,stroke-width:1.4px,stroke-dasharray:5 4,color:#5f6b76;
  classDef ext fill:#f4f6f8,stroke:#9aa7b2,stroke-width:1.2px,color:#26323c;
```

</details>

![To-be process, part 2: from compliance to the outcome](diagrams/process-2-compliance-to-outcome.png)

<details><summary>Mermaid source</summary>

```mermaid
flowchart TD
  P([Plan approved]) --> CK[Compliance and KYC: exclusion check and KYC check, every screening]
  CK --> CKQ{Verdict}
  CKQ -- Flag --> X[Item to the flagged lane, Rethabile tagged, case posted in the EXCO Slack channel]
  X --> XQ{EXCO}
  XQ -- Exception, grounds logged --> SP
  XQ -- Not compliant --> KZ([Finished: not compliant])
  CKQ -- Clear --> SP[Spatial Analysis, DFFE for ground mount]
  SP --> FC[Fact check and report composition]
  FC --> R[Env and land reps review and finalise in SharePoint]
  R --> K([Outcome summary to the requester: costing inputs, high risks, go or conditional])
  class CK,SP,FC,R proc;
  class CKQ,XQ dec;
  class X wait;
  class P,K,KZ term;
  classDef proc fill:#eef3f8,stroke:#0071B5,stroke-width:1.5px,color:#26323c;
  classDef dec fill:#ffffff,stroke:#C82012,stroke-width:1.5px,color:#26323c;
  classDef gate fill:#fdecea,stroke:#C82012,stroke-width:1.2px,color:#C82012;
  classDef wait fill:#fff6e0,stroke:#9a6b00,stroke-width:1.5px,color:#7a5500;
  classDef term fill:#0071B5,stroke:#0071B5,color:#ffffff;
  classDef later fill:#f4f6f8,stroke:#9aa7b2,stroke-width:1.4px,stroke-dasharray:5 4,color:#5f6b76;
  classDef ext fill:#f4f6f8,stroke:#9aa7b2,stroke-width:1.2px,color:#26323c;
```

</details>

## 2. Screening Coordinator

Code: `src/Sae.Screening.Workflow` (the graph in `ScreeningWorkflow.cs`, the steps in `Steps/`), the API in `src/Sae.Screening.Api`.

### Jobs to be done

> When a screening request arrives, take it from raw inputs to a defendable go, conditional or no-go outcome against our template, so the team frees about six days per screening for real judgement instead of mechanical checking.

| Dimension | What it means |
|---|---|
| Functional | A complete screening end to end: completeness and correctness checks, QGIS layer checks, DFFE rating for ground mount, KYC and compliance, and a structured report with an outcome summary. |
| Emotional | Take away the fear of missing something. The agent carries the load and shows exactly where every screening is, so nothing sits unseen. |
| Social | Defendable to funders, regulators and the investment committee: every claim sourced, every step logged, no black box. |

| Job | Priority |
|---|---|
| Return a clear go, conditional or no-go outcome, every claim sourced and every step logged | must |
| Cut a screening from about seven days to about one, freeing expert time for judgement | must |
| Show the live status of every screening in one place | must |
| Catch missing or wrongly provided information before it delays a screening | should |
| Remove the manual steps around the assignment: folder setup, card moves and status updates (the assignment itself stays with a person) | should |
| Let each team member see only their own screenings at a glance | nice |
| Apply the sustainability and exclusion lens, flagging reputational and compliance risks even under pressure to close | should |

### User stories

| ID | Story | Notes | Status | Priority |
|---|---|---|---|---|
| US-1 | **Centralized Kanban overview**<br>As the environmental screening manager, I want one centralized Kanban overview of every screening and its live status, so that I always know where each screening is without chasing it. | Agreed. The board is recreated as a Kanban view with lanes by status. Assigning the environmental representative is the kickoff of the process. | agreed | must |
| US-2 | **One-step intake with all information**<br>As a requester from another department, I want to submit a screening request with all project information in one form, so that the team receives everything needed to start screening. | The request carries the full field set. It lands on the board and notifies the manager by email. | agreed | must |
| US-3 | **Completeness gate on submit**<br>As the screening manager, I want the form to block submission until all required fields are present, so that I never receive an incomplete screening request. | Fields can be made compulsory. Site ID is already compulsory. Which other fields are required: to confirm. | capturing | must |
| US-4 | **Catch wrongly provided information**<br>As the screening manager, I want incoming requests checked for correctness, not only completeness, so that wrongly provided information is caught before it delays the screening. | The real failure is often wrong info, not missing info (e.g. the footprint or property). Without it a screening cannot run, so it bounces back. | capturing | should |
| US-5 | **SharePoint workspace per screening**<br>As the environmental representative, I want a SharePoint folder per screening named by site name and site ID, holding the right form, so that land and environmental reps work in one place. | An environmental representative is assigned per project; the folder is their shared workspace. | agreed | must |
| US-6 | **The right form per project type**<br>As the environmental representative, I want the correct screening form by project type, light for rooftop and full for ground mount, so that we run the right depth of screening. | As-is practice. Confirms the scope gate: rooftop light, ground full. | agreed | must |
| US-7 | **Sales and engineering reps on every request**<br>As the screening manager, I want both the sales and the engineering representative captured on each request, so that when information is missing the agent notifies the right person. | Fully agreed. On missing info the agent notifies the sales or engineering rep and cc's the environmental rep. | agreed | must |
| US-8 | **Outcome summary to the requester**<br>As the requester or engineer, I want an email summary of the outcome when the screening is finalized, so that I get what I need without reading the full report. | The department seldom reads the full report. The summary gives costing inputs, high risks, or why it is a no-go. Then it is closed off. | agreed | must |
| US-9 | **Auto-provision the SharePoint workspace**<br>As the environmental representative, I want the system to automatically create the SharePoint folder and subfolders, organize the files and notify me, so that I do not set it up by hand. | Confirmed. Folder named site name plus site ID. The agent then starts once site and geo data are clear. | agreed | should |
| US-10 | **Automated DFFE and KYC checks**<br>As the screening analyst, I want the agent to run the DFFE tool for ground-mount projects and the KYC checks automatically, so that the mechanical checks are done before I review. | DFFE via the DFFE website, ground mount only. KYC checks integrated in the system. | capturing | must |
| US-11 | **Agent advances the Kanban cards itself**<br>As the screening manager, I want the agent to move each item forward through the Kanban lanes as it works, so that no one moves cards by hand and the pipeline reflects reality. | Agreed, reduces manual steps. Oversight stays via the assigned env rep. Needs the Monday integration. | agreed | should |
| US-12 | **Agent writes live progress into each item**<br>As the screening manager, I want to open an item and see what the agent has done and is doing, so that I know exactly where things are. | Emailed the sales rep, received the reply, still running a check. Needs a proper Monday.com integration. | agreed | should |
| US-13 | **Assignment by a person, the agent waits for it**<br>As the screening manager, I want the environmental representative assigned by a person in the daily huddle, and the agent to wait for that assignment before it sets anything up, so that workload and expertise decide who screens. | Latest decision (C-14, R-015): a person assigns in the daily huddle; the agent never assigns. The workflow waits on the assignment request port; the daily /jobs/stale job raises an item that waits too long. | agreed | must |
| US-14 | **Coordinator plans and delegates to specialists**<br>As the Coordinator agent, I want to plan from the gathered information and delegate to the six specialists, so that each part of the screening is handled by the right one. | Planning logic: the exclusion check and the KYC check always run (C-06); it plans Spatial Analysis and DFFE from Gabby's brain-dump knowledge sources. Intake and triage is done upfront. | agreed | must |
| US-15 | **Filter the Kanban per person**<br>As a team member, I want to filter the Kanban on my name, so that I see only my assigned screenings and where they are. | Practical point once the fields are added. Everyone creates their own filter. | agreed | nice |
| US-16 | **Hard stop and escalate KYC or exclusion flags**<br>As the screening manager, I want a KYC or exclusion flag to be a hard stop before spatial or DFFE runs, escalated to XCO, so that a non-compliant project never consumes a full screening. | Flagged to XCO via Rethabile for a person-to-person decision, not to sales. Sales is only involved once XCO has decided. The agent comments and tags on the Monday item and asks continue or stop. Exception: continue. Not compliant: move to Finished. | agreed | must |
| US-17 | **Compliance and exclusions run early**<br>As the screening manager, I want KYC and the exclusion checks grouped and run early, before the full screening, so that we never waste effort on a client or project that should be excluded. | Funders requirement. Ideally owned by sales and done before engineering; today it sits with the screening team. The Compliance agent groups the KYC flags and the exclusion list. | capturing | should |
| US-18 | **Plan approved by a human before execution**<br>As the screening manager, I want the Coordinator to write its plan as a Word doc in SharePoint, post a Monday note tagging me with the link, and wait for my go-ahead before it executes, so that I can review and adjust the plan in place first. | Key human-in-the-loop gate. The plan opens with the project summary pulled from Monday (sizing, responsible, dates, location) and links the geographical layers in SharePoint it is about to run, so the rep can sanity-check before execution. An example plan already sits in the SharePoint folder. The rep edits in place and gives the go-ahead. | agreed | must |
| US-19 | **Use the organisation's existing KYC tool**<br>As the organisation, I want the Compliance agent to use the KYC tool we already use and pull its report in, so that KYC is not a separate new system. | SearchWorks is the KYC tool: the report PDF in 04 Compliance, or the API after SearchWorks signs off (see CK-03). | capturing | should |

### Flow: the workflow

Each box is an executor; each request port is a wait for a person. The run is checkpointed at every port and resumes
when the answer arrives (a Monday comment, a column change or a Slack reply), days later if needed.

![The Coordinator workflow: executors, conditional edges and the four request ports](diagrams/coordinator-workflow.png)

<details><summary>Mermaid source</summary>

```mermaid
flowchart TD
  S([Monday webhook: new item. Every request port is checkpointed to file or Cosmos DB and resumes days later]) --> I[intake_check]
  I -- missing --> RI[request_info: tag sales or engineering rep]
  RI --> P1[/request port: missing_info/]
  P1 --> I
  I -- complete --> AS[assign: is the env rep on the item]
  AS -- unassigned --> P2[/request port: assignment, set in the daily huddle/]
  P2 --> AS
  AS -- assigned --> PR[provision: SharePoint folder, subfolders, form]
  PR --> PL[plan: Word document from the brain dump knowledge]
  PL --> P3[/request port: plan_approval, env rep only/]
  P3 -- changes --> PL
  P3 -- approved --> CF[compliance_first]
  CF -- flag --> P4[/request port: xco_decision, Slack thread, Monday or 10 min poll/]
  P4 --> RD{record_decision}
  RD -- not compliant --> CL([close_not_compliant])
  RD -- exception --> DG
  CF -- clear --> DG[delegate: Spatial Analysis, DFFE]
  DG --> CO[compose: fact check, report, Screening result.json]
  CO --> DL([deliver: Monday, summary to requester])
  class I,RI,AS,PR,PL,CF,DG,CO proc;
  class RD dec;
  class P1,P2,P3,P4 wait;
  class S,CL,DL term;
  classDef proc fill:#eef3f8,stroke:#0071B5,stroke-width:1.5px,color:#26323c;
  classDef dec fill:#ffffff,stroke:#C82012,stroke-width:1.5px,color:#26323c;
  classDef gate fill:#fdecea,stroke:#C82012,stroke-width:1.2px,color:#C82012;
  classDef wait fill:#fff6e0,stroke:#9a6b00,stroke-width:1.5px,color:#7a5500;
  classDef term fill:#0071B5,stroke:#0071B5,color:#ffffff;
  classDef later fill:#f4f6f8,stroke:#9aa7b2,stroke-width:1.4px,stroke-dasharray:5 4,color:#5f6b76;
  classDef ext fill:#f4f6f8,stroke:#9aa7b2,stroke-width:1.2px,color:#26323c;
```

</details>

## 3. Compliance & KYC agent

Code: `src/Sae.Screening.Compliance`, rules and prompts in `resources/compliance`. Design: [`compliance-kyc.md`](compliance-kyc.md).

### Jobs to be done

> When a screening plan is approved, check the customer and the project against our exclusions and KYC standards, so that a flagged deal reaches EXCO with a clear, reasoned case before anyone spends effort on a full screening.

| Dimension | What it means |
|---|---|
| Functional | Run the exclusion check against Annexure A and the KYC check on the customer, write one check document with a clear or flag verdict and the basis for every finding, and route a flag to Rethabile and EXCO. |
| Emotional | Confidence that nothing slips through, without the team chasing links and copying findings by hand. |
| Social | A decision that stands up to funders, EXCO, customers and SearchWorks: every finding sourced, every exception logged, sensitive data kept inside Solar Africa's own environment. |

| Job | Priority |
|---|---|
| Check every approved plan against the exclusion list (Annexure A) | must |
| Check the customer and parent company for reputational, legal, social, environmental and ESG risk | must |
| Use the SearchWorks report as the KYC check; research online only to clarify exclusions | must |
| Give a clear or flag verdict, with the reasons for clear and the basis for every flag | must |
| Put the findings in a separate check document, so the main screening stays readable | must |
| Bring a flag to EXCO with what they always need, and capture their decision with grounds | must |
| Weigh the contract type: a PPA carries more customer risk than an outright purchase | should |
| Skip the KYC check only when the team agrees it is not needed, and say why (open: until then KYC always runs) | should |
| Keep an eye on chosen clients after the screening, without re-checking everyone | should |
| Handle personal information on private individuals within POPIA | must |

### User stories

| ID | Story | Notes | Status | Priority |
|---|---|---|---|---|
| CK-01 | **Exclusion check against Annexure A**<br>As the screening manager, I want every approved plan checked against Annexure A, so that no project Solar Africa or the funder does not accept goes into a full screening. | Annexure A lives in the SharePoint folder. Any single hit is a flag; the company keeps the discretion to accept the risk via EXCO. | agreed | must |
| CK-02 | **KYC check on the customer**<br>As the screening manager, I want the client and its parent company checked for sanctions, embargoes, legal review, social and environmental concerns, ESG flags and reliability, so that we know the reputational risk before we commit. | Reputational risk is the core: for example a customer in many legal battles. | agreed | must |
| CK-03 | **SearchWorks is the KYC check**<br>As the screening manager, I want the KYC check to use the SearchWorks report, the downloaded PDF if there is no integration, so that the agent follows the company's own stance on KYC. | Online research only clarifies exclusions and adds notes. API and user access to confirm with SearchWorks. | agreed | must |
| CK-04 | **A structured verdict with reasons**<br>As the environmental representative, I want a clear or flag verdict that explains why it is clear, or on what basis it is flagged, so that I can trust it without redoing the research. | Every finding is in there, with its source. | agreed | must |
| CK-05 | **A separate check document**<br>As the screening manager, I want the findings in a separate Compliance and KYC document in the SharePoint folder, so that the main screening document stays readable when a client has many findings. | Annexed to the screening. A flagged client can carry 15 or more links. | agreed | must |
| CK-06 | **Monday updated when the check is done**<br>As the environmental representative, I want a note on the Monday item with the link to the check document and the item moved to the right lane, so that I see the result where I already work. | On a flag: the flagged lane and a tag for Rethabile. | agreed | must |
| CK-07 | **Flags raised to EXCO in Slack**<br>As Rethabile, I want a flag posted in the EXCO Slack channel with the check document, the contract type, a brief project description and the issue, so that EXCO has what it always asks for. | The existing EXCO channel. Needs a Slack app for the agent (IT). | agreed | must |
| CK-08 | **EXCO decision captured with grounds**<br>As the screening manager, I want the agent to pick up EXCO's decision from the Slack thread and log any exception with who, when and the grounds on the Monday item, so that every exception is auditable. | Any sign of an okay is enough; the agent does not ask back for grounds. Grounds are logged when given. | agreed | must |
| CK-09 | **Not compliant closes the item**<br>As the screening manager, I want a no from EXCO to move the item to Finished (not compliant), so that the board shows it is closed and no screening effort is spent. | Last stage on the Kanban board. | agreed | must |
| CK-10 | **Contract type weighs in**<br>As the screening manager, I want the KYC check to take the contract type into account, so that a PPA, where Solar Africa owns the assets, gets a harder look at whether the customer can keep paying. | PPA or outright purchase. The board field becomes a fixed choice. | capturing | should |
| CK-11 | **Deep dive before EXCO**<br>As the environmental representative, I want to add my own reasoning to a flag before it goes to EXCO, so that I can show when a project is not actually excluded. | Optional step on a flag. | capturing | should |
| CK-12 | **When the KYC check may be skipped (open)**<br>As the screening manager, I want the agent to skip the KYC check only when the team has agreed it is not needed, and say why, so that we do not repeat checks without reason. | Open with the team. Until a rule is agreed, KYC runs on every screening next to the exclusion check (C-06, R-034): `kyc.skip_when` in resources/compliance/rules.yaml is empty. | open | should |
| CK-13 | **Monitoring is a choice per client**<br>As the screening manager, I want a monitor yes or no flag on the Monday item, so that only the clients we choose are re-checked later and we do not pay to re-screen every client every week. | Feedback loop: the team decides which clients to keep an eye on and which are done. DocFox kept screened companies on file and notified when a client later became a concern, for example a new sanctions listing. If SearchWorks does the same, the agent can use its alerts instead of re-checking itself. | capturing | should |
| CK-14 | **Stop when the proposal is lost**<br>As the screening manager, I want monitoring to stop when we do not win the proposal, so that the agent no longer researches a company that is not our client. | Screenings are done for a proposal; a lost proposal ends the check. | capturing | should |
| CK-15 | **POPIA for private individuals**<br>As the organisation, I want KYC on private individuals, such as ID numbers, handled within POPIA, so that we only collect, share and keep what we need. | For a company the screening works without personal information; for a private individual it needs the ID number. Personal data stays in the screening folder; the Slack message and the logs carry no ID numbers. Lawful basis and retention to confirm. | capturing | must |
| CK-16 | **KYC data used for this check only**<br>As the organisation, I want KYC information to stay within the Compliance and KYC check, so that it is never reused by other agents or for other purposes. | The Coordinator and other agents see the verdict and the document link only. | agreed | must |

### Flow

![The Compliance & KYC agent flow](diagrams/compliance.png)

<details><summary>Mermaid source</summary>

```mermaid
flowchart TD
  A[Plan approved] --> B[Load Annexure A from SharePoint, versioned]
  B --> E[Exclusion check: project and company activities against Annexure A]
  E -. clarify what the company does .-> W[Online research: Tavily, SharePoint, notes only]
  A --> K[KYC check on the client and parent company]
  K --> SW[SearchWorks report: PDF in 04 Compliance, or the API after sign-off]
  K -. supplementary .-> W
  SW --> M{Same reg. no.?}
  M -- Yes --> FL[Finding counts]
  M -- No number known, sanctions or embargo --> FL2[Finding to confirm by a person]
  M -- Different company --> N[Note only]
  E --> V
  FL --> V
  FL2 --> V
  N --> V
  W --> V{Verdict}
  V -- clear or flag, weighed by contract type --> D[Check document in 04 Compliance, personal data redacted elsewhere]
  D --> MO[Monday: note with link, compliance column]
  MO --> VQ{Flag?}
  VQ -- No --> C([Continue to Spatial and DFFE])
  VQ -- Yes --> X[Flagged lane, Rethabile tagged, EXCO Slack message: contract type, project, issue, document]
  X --> XD{EXCO}
  XD -- Any okay --> EXC[Exception logged: who, when, grounds] --> C
  XD -- No --> NC([Finished: not compliant])
  class A,B,E,K,SW,FL,N,D,MO,X,EXC proc;
  class M,V,VQ,XD dec;
  class FL2 gate;
  class W later;
  class C,NC term;
  classDef proc fill:#eef3f8,stroke:#0071B5,stroke-width:1.5px,color:#26323c;
  classDef dec fill:#ffffff,stroke:#C82012,stroke-width:1.5px,color:#26323c;
  classDef gate fill:#fdecea,stroke:#C82012,stroke-width:1.2px,color:#C82012;
  classDef wait fill:#fff6e0,stroke:#9a6b00,stroke-width:1.5px,color:#7a5500;
  classDef term fill:#0071B5,stroke:#0071B5,color:#ffffff;
  classDef later fill:#f4f6f8,stroke:#9aa7b2,stroke-width:1.4px,stroke-dasharray:5 4,color:#5f6b76;
  classDef ext fill:#f4f6f8,stroke:#9aa7b2,stroke-width:1.2px,color:#26323c;
```

</details>

## 4. Spatial Analysis agent

Code: `src/Sae.Screening.Spatial`, the layer catalogue in `resources/spatial`. Design: [`spatial.md`](spatial.md).

### Jobs to be done

> When a screening plan is approved, run every spatial layer against the site the way the team does it in QGIS, so that every overlap and proximity is found, read and rated, and the representative knows exactly what to verify on site.

| Dimension | What it means |
|---|---|
| Functional | Layer by layer: overlap and buffer, the attribute that matters, the risk by the team's rules, one findings document that feeds the screening checklist and Appendix B. |
| Emotional | No fear of missing something on page ten, and far less mechanical layer checking in QGIS. |
| Social | Defendable: every finding states the layer, its source and date, the buffer and the attribute; desktop findings are framed as items to verify, not verdicts. |

| Job | Priority |
|---|---|
| Run every layer, national plus the site's province, the same way on every screening | must |
| Check overlap and proximity per layer, with the buffer from the catalogue | must |
| Read the attribute that matters per hit, and rate the risk by the team's rules | must |
| Write the spatial findings document: yes or no per layer, attributes, risk | must |
| Feed the screening checklist and the Appendix B trigger lists | must |
| Mark high-risk items as the focus of an on-site investigation, never stop the screening | must |
| Keep the layers and rules updatable as new data becomes available | should |
| Check imagery: is the wetland really a wetland, is the building older than 60 years | nice |

### User stories

| ID | Story | Notes | Status | Priority |
|---|---|---|---|---|
| SP-01 | **The standard layers**<br>As the environmental team, I want the agent to use our standard screening layers, so that every screening runs on the same data. | Layers for the whole country and per province, in SharePoint (spatial data used to screen), mirrored to Azure Files for the agent. | agreed | must |
| SP-02 | **The province is picked from the site**<br>As the screening analyst, I want the agent to work out the province from the site, so that I do not have to state it. | Screen the province files plus the national layers; other provinces are marked not applicable. | agreed | should |
| SP-03 | **Overlap per layer**<br>As the screening analyst, I want every layer checked for overlap with the site polygon, so that nothing is skipped. | In QGIS terms: intersection. There can be several hits per layer. | agreed | must |
| SP-04 | **Buffers drawn by the agent**<br>As the screening analyst, I want the agent to draw the buffers itself from the catalogue, so that I do not have to prepare buffer layers. | Examples from the session: a river 100 m, a wetland 500 m, other renewable projects 30 km, proximity to a protected area. | agreed | must |
| SP-05 | **The attribute that matters**<br>As the screening analyst, I want the attribute of every hit, for example which biodiversity area or which river and how modified, so that I know what the overlap means. | Not just 'intersects a biodiversity area' but which one: CBA, ESA, degraded. | agreed | must |
| SP-06 | **Risk from the attribute rules**<br>As the screening manager, I want the risk set by our rules per attribute value, so that a CBA and a degraded area are not treated the same. | Gabby needs time to populate the rules: a table and a recording. | capturing | must |
| SP-07 | **A spatial findings document**<br>As the environmental representative, I want a checklist of yes or no per layer with the attribute and the risk, so that I can review it quickly. | Saved in 02 Spatial. | agreed | must |
| SP-08 | **Checklist and Appendix B**<br>As the screening manager, I want the findings to populate the screening checklist and Appendix B, so that the triggered approvals and requirements follow. | Appendix B: trigger lists for environmental approvals; it feeds back into the main checklist. | agreed | must |
| SP-09 | **High risk is an on-site check**<br>As the environmental representative, I want high-risk items flagged as the focus of an on-site investigation, not as a no-go, so that a desktop error does not kill a project. | A wetland may be a dam on imagery; a rare species needs a site visit. The report may advise a fatal flaw assessment. | agreed | must |
| SP-10 | **The report is always produced**<br>As the screening manager, I want the screening to continue and the report produced even when it is negative, so that environmental's evidence is complete. | Only a KYC or exclusion stop by EXCO ends a screening early. | agreed | must |
| SP-11 | **Updatable layers and rules**<br>As Gabby, I want to update layers and rules as new data becomes available, without a rebuild. | First version: programmed in the catalogue. Later: a settings screen. Gabby's QGIS model export is an option to compare. | agreed | should |
| SP-12 | **Imagery checks**<br>As the screening analyst, I want the agent to look at imagery for a suspect hit and for the age of a building, so that fewer false flags reach me. | Is it really a wetland or a dam; is the building older than 60 years (heritage). Nice to have, later. | capturing | nice |

### Flow

![The Spatial Analysis agent flow](diagrams/spatial.png)

<details><summary>Mermaid source</summary>

```mermaid
flowchart TD
  A([Compliance clear or EXCO exception]) --> G[Read the site: KML, shapefile or WKT; a point is accepted for a rooftop. An invalid file is caught at intake]
  G --> PJ[Project to UTM and find the province]
  PJ --> L[Select the layers: national plus the site's province, from the catalogue]
  L --> O{Per layer: overlap or within the buffer?}
  O -- No --> NO[Layer marked: no]
  O -- Yes --> AT[Read the attribute that matters per hit, for example CBA or ESA, which river]
  AT --> RK[Risk from the attribute rules, Appendix B triggers]
  NO --> DOC
  RK --> DOC[Spatial findings document in 02 Spatial: yes or no per layer, attribute, risk]
  DOC --> HI{High risk?}
  HI -- Yes --> OS[Focus of the on-site investigation, never a stop]
  HI -- No --> NX([To fact check and report])
  OS --> NX
  class G,PJ,L,NO,AT,RK,DOC,OS proc;
  class O,HI dec;
  class A,NX term;
  classDef proc fill:#eef3f8,stroke:#0071B5,stroke-width:1.5px,color:#26323c;
  classDef dec fill:#ffffff,stroke:#C82012,stroke-width:1.5px,color:#26323c;
  classDef gate fill:#fdecea,stroke:#C82012,stroke-width:1.2px,color:#C82012;
  classDef wait fill:#fff6e0,stroke:#9a6b00,stroke-width:1.5px,color:#7a5500;
  classDef term fill:#0071B5,stroke:#0071B5,color:#ffffff;
  classDef later fill:#f4f6f8,stroke:#9aa7b2,stroke-width:1.4px,stroke-dasharray:5 4,color:#5f6b76;
  classDef ext fill:#f4f6f8,stroke:#9aa7b2,stroke-width:1.2px,color:#26323c;
```

</details>

## 5. Architecture

![Architecture: the C# service on an Azure Container App, Monday as the hub](diagrams/architecture.png)

<details><summary>Mermaid source</summary>

```mermaid
flowchart TB
  subgraph MON[Monday.com]
    F[Intake form] --> BD[Screening board]
  end
  subgraph AZ[Solar Africa Azure tenant]
    direction TB
    subgraph CA[Azure Container App]
      API[ASP.NET Core API: webhooks, OAuth, jobs] --> WF[Agent Framework workflow: the Coordinator]
      WF --> SPEC[Specialists: Compliance and KYC, Spatial]
    end
    COS[(Cosmos DB: checkpoints, index)]
    AF[(Azure Files: 7 GB layers)]
    KV[Key Vault]
    LLM[Foundry: Claude, fallback Azure OpenAI]
    DEVOPS[Azure DevOps pipeline] --> CA
  end
  subgraph M365[Microsoft 365]
    SPO[SharePoint: screening folders, Annexure A, layers]
  end
  subgraph EXT[External]
    SWK[SearchWorks]
    TV[Tavily web search]
    SL[Slack: EXCO channel]
    DFFE[DFFE screening tool]
  end
  BD -- webhook --> API
  WF -- GraphQL via OAuth app: notes, lanes, mentions --> BD
  WF --> COS
  SPEC --> AF
  CA --> KV
  WF --> LLM
  SPEC --> LLM
  WF -- Graph, Sites.Selected --> SPO
  SPEC --> SWK
  SPEC -. governance review .-> TV
  WF --> SL
  SL -- thread replies --> API
  SPEC -. later .-> DFFE
  class F,BD,API,WF,SPEC,KV,LLM,DEVOPS,SPO proc;
  class COS,AF ext;
  class SWK,TV,SL ext;
  class DFFE later;
  classDef proc fill:#eef3f8,stroke:#0071B5,stroke-width:1.5px,color:#26323c;
  classDef dec fill:#ffffff,stroke:#C82012,stroke-width:1.5px,color:#26323c;
  classDef gate fill:#fdecea,stroke:#C82012,stroke-width:1.2px,color:#C82012;
  classDef wait fill:#fff6e0,stroke:#9a6b00,stroke-width:1.5px,color:#7a5500;
  classDef term fill:#0071B5,stroke:#0071B5,color:#ffffff;
  classDef later fill:#f4f6f8,stroke:#9aa7b2,stroke-width:1.4px,stroke-dasharray:5 4,color:#5f6b76;
  classDef ext fill:#f4f6f8,stroke:#9aa7b2,stroke-width:1.2px,color:#26323c;
```

</details>

## The other specialists

DFFE Interpreter, Fact-Checker and Report Composer are designed in later sessions. Their place in the flow is fixed
(`delegate` and `compose` in the workflow); their stories follow from those sessions.
