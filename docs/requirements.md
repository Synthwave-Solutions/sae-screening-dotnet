# SAE Environmental Screening Agent: requirements catalogue

Compiled 2026-11-12 from the meeting recordings, read at sentence level. Purpose: a list of testable requirements to check against the automated tests in the repositories.

## Sources

| Code | Meeting | Fireflies ID | Read | Used |
|---|---|---|---|---|
| K0 | 2026-04-17 Kick Off SAE Consultancy Trajectory | 01KPDN1BTHK97JCX3VVECXPCDE | fully | yes, a few points (mostly AI League framework and pain points) |
| P2 | 2026-04-24 South Africa Energy Pt.2 (process deep dive) | 01KPZQWPR0C0DE52DYNNFWDR1F | fully | yes |
| D3 | 2026-05-06 agent design and data requirements | 01KQYJMMN03S28YZHSVZJKJN7R | fully | yes |
| - | 2026-05-15 scoring and admin agent build in Copilot Studio | 01KRNS2TEGAZBR93C1N314ZFH8 | opening read fully, rest keyword-checked | no: about the admin/inbox agent, not the screening agent |
| - | 2026-05-22 Copilot Studio tool integrations | 01KS7SJH5HF9PV0N416PSFXZDH | first quarter read fully, rest keyword-checked | no: admin coordinator agent; states the environmental screening system is "parked" (1:40:21) |
| - | 2026-05-29 knowledge bases, due diligence agent | 01KSSSR31CW89DQXYQMK71H7VA | first half read fully, rest keyword-checked | no: Copilot Studio training and the due diligence consolidator |
| - | 2026-06-12 value session | 01KTXV8MQ7HY1P4DA72TJRT8BA | keyword-checked plus env passages read | no: training wrap-up; screening system moved to "phase two" (45:12) |
| - | around 2026-10-20 | none | list 2026-10-15 to 2026-10-25 checked (44 meetings) | no environmental screening session exists in that window |
| S2 | 2026-11-03 working session 2 (Coordinator) | 01M6GMHDT19G8ERSJXVES9SJ60 (local file) | fully | yes |
| S3 | 2026-11-10 working session 3 (Compliance & KYC, Spatial) | 01M72N3PZ6DHD11EPQK52PBDWD (local file) | fully | yes |

Cross-checked, not treated as truth: `share/sae-process-live/gen_live.py` (USER_STORIES, ADRS, S3C_*, S3S_*) and `outputs/onboarding/SAE Environmental Screening - Technical Plan and Agent PRD v1.2.md`. Rows sourced only from those files say "board/tech plan only".

Timestamps are the start time of the sentence in the recording (mm:ss or h:mm:ss). Speaker labels are not used; names appear only where the text itself names the person.

Status: **agreed** (explicitly settled in a meeting), **discussed** (raised and leaned towards, not settled), **open** (unresolved or conflicting), **nice-to-have** (explicitly parked as nice or later). Where meetings conflict, the row states the latest position and the conflict is listed below the table.

## Catalogue

| ID | Requirement | Area | Source | Status | Testable in code |
|---|---|---|---|---|---|
| R-001 | The intake form blocks submission until every compulsory field is filled, with Site ID always compulsory. | intake | S2 19:56, 20:38, 58:17; S3 08:09 | agreed (which other fields are compulsory: open) | partly: the Monday form setting is configuration; the board setup script and the agent-side required-field validator can be unit tested |
| R-002 | The request captures project links, size/footprint, property, infrastructure components, requester, screening type (rooftop or ground mount), contract type, building ages, servitudes, infrastructure heights, existing documentation, spatial data (KML or shapefile) and due date. | intake | S2 18:25; P2 1:02:43 | agreed (full list to verify against Gabby's recording) | yes: field mapping and normalisation of a Monday item into the request model |
| R-003 | The request captures both the sales representative and the engineering representative. | intake | S2 24:48, 25:54, 58:17; S3 08:09 | agreed | yes: model and validator test |
| R-004 | The request captures the registered company name and company registration number needed for KYC. | intake | S2 24:48 | agreed | yes: validator test |
| R-005 | A missing contract type does not block the screening, while a missing footprint, property or infrastructure description does. | intake | S2 21:50 | discussed | yes: validator test per field |
| R-006 | When a new item lands on the board, the intake and triage check runs automatically and verifies site ID, spatial data, required layers and KYC information before any planning. | intake | S2 25:54, 58:17; S3 08:35 | agreed | yes: graph test from webhook payload to intake result |
| R-007 | The intake check detects wrongly provided spatial data, in particular a point where a ground-mount screening needs a polygon (a point is acceptable for rooftop). | intake | S2 23:24 | discussed | yes: geometry-type check per screening type |
| R-008 | When information is missing or wrong, the agent notifies the responsible sales or engineering representative, keeps the assigned environmental representative informed, and repeats until the information is complete. | intake | S2 29:34, 30:05, 58:17; S3 08:35 | agreed (channel open, see C-03) | yes: loop test with a mocked notifier |
| R-009 | Missing company or KYC data is requested from the sales representative and missing project or technical data from the engineering representative. | intake | S2 24:48 | agreed | yes: recipient routing test |
| R-010 | A request that does not progress (for example a week) or nears its due date is surfaced for human intervention; the due date is the hard stop. | intake | S2 09:06, 10:16 | discussed | yes: time-based escalation test with a fake clock |
| R-011 | Intake classifies the project as rooftop or ground mount and the screening depth and steps follow from that type. | intake | P2 1:01:14; D3 1:07:32, 1:11:01; S2 26:55 | agreed | yes: routing test per type |
| R-012 | Intake supports a high-level screening path that continues with partial information instead of erroring out, distinct from a full screening. | intake | D3 1:09:35 | open | no: the rules for the high-level path are not defined yet |
| R-013 | Intake validates inputs against an input-completeness rule set and SAE's file naming conventions held as knowledge files. | intake | D3 1:08:08 | discussed | yes: rule-file driven validator test |
| R-014 | Intake extracts metadata (geometry, location) from the KML or shapefile. | intake | D3 1:07:32 | discussed | yes: parser test on sample KML and shapefile |
| R-015 | The environmental representative is assigned by a person (daily huddle); the agent does not auto-assign. | assignment | S2 30:19, 31:13, 36:17, 37:38; S3 08:35; D3 1:06:20 | agreed (latest; see C-14) | yes: assert no assignment write is made by the agent |
| R-016 | Assigning an environmental representative on the item is the event that starts workspace provisioning and the coordinator's planning. | assignment | S2 31:18, 31:26; S3 09:06 | agreed | yes: webhook on the assignee column triggers provisioning |
| R-017 | Agent questions and escalations go to the person or people assigned on the item, not to a fixed manager. | assignment | D3 1:03:54, 1:04:27, 1:05:55 | discussed | yes: recipient resolution test |
| R-018 | If the first assignee does not respond within a set time, the agent escalates to the next assignee. | assignment | D3 1:06:20 | discussed | yes: timeout escalation test |
| R-019 | Each team member can filter the Kanban on their own name. | assignment | S2 37:49, 1:03:12 | nice-to-have | partly: Monday UI feature; the setup script can be tested to create a person column |
| R-020 | After assignment the system creates a SharePoint folder named with site name and site ID, with subfolders, in the existing folder structure. | workspace | S2 26:55, 28:09; S3 09:06 | agreed | yes: mocked Graph call and naming test |
| R-021 | The system puts the information from the request form into the new folder. | workspace | S2 28:09; S3 09:20 | agreed | yes: mocked Graph upload test |
| R-022 | The system places the right screening form in the folder: the rooftop form or the ground-mount form. | workspace | S2 26:55 | discussed | yes: template selection test |
| R-023 | The system notifies the environmental representative that the folder exists and the screening has started. | workspace | S2 28:09; S3 09:20 | agreed | yes: notification test |
| R-024 | The SharePoint site and folder path are configuration, not code, because a metadata-based folder migration is coming. | workspace | S2 1:31:06, 1:34:24 | discussed | yes: config test, no hardcoded path |
| R-025 | Before any specialist runs, the coordinator writes its analysis plan as a Word document in the screening's SharePoint folder. | plan | S2 48:02, 58:17; S3 09:30 | agreed | yes: document creation test |
| R-026 | The plan opens with a project summary taken from the Monday item: sizing, responsible person, committed dates and location. | plan | S2 49:42 | agreed | yes: plan content test |
| R-027 | The plan names the client and parent company and states which compliance checks will run (exclusion and KYC). | plan | S2 53:53; S3 09:30, 12:02 | agreed | yes: plan content test |
| R-028 | The plan states the spatial model it will run: layers and buffers, referencing the layer files in SharePoint, plus its assumptions. | plan | P2 57:27; S2 50:41, 52:21; S3 38:42 | agreed | yes: plan content test |
| R-029 | The plan states explicitly whether DFFE is triggered (rooftop: not triggered). | plan | S2 53:53 | agreed | yes: plan content test per type |
| R-030 | The coordinator posts an update on the Monday item that tags the environmental representative with the link to the plan. | plan | S2 48:02; S3 10:00 | agreed | yes: mocked Monday comment test |
| R-031 | Nothing beyond planning runs until the environmental representative approves; the representative can edit the plan in place, request changes or approve. | plan | S2 48:02; S3 10:00 | agreed | yes: interrupt and resume test on the graph |
| R-032 | The coordinator forms the plan using Gabby's brain dumps as knowledge sources. | plan | S2 48:02 | agreed | no: plan quality is model judgement; only the loading of knowledge files is testable |
| R-033 | After plan approval the compliance and KYC check runs first, before spatial analysis and DFFE. | compliance | S2 43:46, 55:54; S3 10:27, 38:20 | agreed (latest; see C-02) | yes: graph ordering test |
| R-034 | Every screening runs both an exclusion check and a KYC check, as two separate items. | compliance | S3 12:39 | agreed (latest; see C-06) | yes: both checks present in every run |
| R-035 | The exclusion check uses Annexure A in the SharePoint folder, which consolidates SAE's adopted list and the funder's list. | compliance | S3 13:01, 13:21, 15:36 | agreed | yes: rules loader test with fixture |
| R-036 | Any Annexure A hit is a flag (criteria are hard knockouts) but never an automatic no-go; EXCO decides. | compliance | S3 13:40, 16:08 | agreed | yes: verdict logic test |
| R-037 | The exclusion check looks at the company and its parent organisation, using online research to establish what the company actually does, including nuance such as revenue share. | compliance | P2 32:21; S2 46:05; S3 21:50, 1:14:18 | agreed | partly: presence of parent lookup and cited sources testable; the judgement is not |
| R-038 | The IFC exclusion criteria are available as supplementary knowledge for the exclusion check. | compliance | S3 1:14:36 | discussed | no: knowledge content, not behaviour |
| R-039 | Funder-specific exclusion lists can be added as new funders arrive. | compliance | D3 1:25:39 | discussed | yes: loader accepts multiple versioned lists |
| R-040 | The compliance output is a structured verdict, clear or flag; a clear verdict explains why, a flag states its basis, and every finding is included. | compliance | S3 22:44 | agreed | yes: output schema test |
| R-041 | The compliance and KYC findings go into a separate check document (annex) saved in the SharePoint folder. | compliance | S3 23:05, 23:23 | agreed | yes: document creation test |
| R-042 | When the check is done, the agent adds a Monday note with the document link and moves the item to the right lane (the flagged lane on a flag). | compliance | S3 23:33 | agreed | yes: mocked Monday test |
| R-043 | The exclusion check records which Annexure A version it used. | compliance | board/tech plan only | open | yes: version field in output |
| R-044 | SearchWorks is the KYC source; the agent follows SAE's own KYC stance and does not substitute its own analysis. | kyc | D3 1:22:10; S3 17:08, 18:19, 21:42 | agreed (latest; see C-08) | partly: source selection testable, reasoning is not |
| R-045 | Without a SearchWorks API, the agent reads the downloaded SearchWorks PDF placed in the screening folder. | kyc | D3 1:23:00; S3 18:05 | agreed | yes: PDF parse test with a fixture |
| R-046 | A direct SearchWorks integration is only built after engaging SearchWorks and getting their agreement. | kyc | S3 35:16, 37:44 | discussed | no: organisational gate |
| R-047 | KYC covers the client (and parent) for sanctions, embargoes, legal review and litigation, social, environmental and ESG concerns, and reliability. | kyc | P2 33:14; S2 44:15; S3 14:21 | agreed | partly: output categories testable, findings quality is not |
| R-048 | Online research is supplementary: it clarifies exclusion triggers and may add notes; the KYC verdict rests on SearchWorks. | kyc | S3 21:50, 22:26 | agreed | yes: rule test that a web-only finding cannot set the KYC flag |
| R-049 | Every compliance and KYC finding cites a verifiable source. | kyc | D3 1:24:24, 1:25:06; S3 22:44 | agreed | yes: schema test, no finding without source |
| R-050 | The KYC check weighs the contract type: a PPA (SAE owns the assets) carries more customer risk than an outright purchase. | kyc | S3 14:21 | discussed | partly: the field is passed and shown; the weighting is judgement |
| R-051 | Contract type is a fixed choice (PPA or outright purchase) on the board. | kyc | board/tech plan only | open | yes: board setup script test |
| R-052 | A KYC or exclusion issue that EXCO decides not to continue is a hard stop: the screening does not proceed. | kyc | S2 55:33; S3 1:12:52 | agreed (latest; see C-09) | yes: graph test, denial ends the run |
| R-053 | On a flag the agent tags Rethabile on the Monday item. | exco | S3 23:33, 25:18 | agreed | yes: mocked Monday test |
| R-054 | On a flag the agent posts in the existing EXCO Slack channel with the check document, contract type, a brief project description and the issue. | exco | S3 24:28, 24:37, 25:18 | agreed | yes: Slack payload test |
| R-055 | EXCO's decision is given in the thread under the agent's message; the agent reads only that thread. | exco | S3 25:51, 1:09:09, 1:10:44 | agreed | yes: thread filter test |
| R-056 | The agent checks the thread for a decision periodically (about every 10 minutes) and tolerates waits of days. | exco | S3 26:15, 1:09:55, 1:10:54 | agreed | yes: polling and resume test with a fake clock |
| R-057 | Any sign of an okay is enough to continue; the agent does not ask back for reasons. | exco | S3 26:46, 28:21 | agreed | partly: decision parsing testable on sample replies; free-form interpretation is model judgement |
| R-058 | An exception is logged on the Monday item: who approved via Slack and the grounds when given. | exco | S3 26:36, 26:57 | agreed | yes: mocked Monday log test |
| R-059 | A denial moves the item to the last lane (finished, not compliant) and ends the screening. | exco | S2 56:02; S3 10:51, 26:27 | agreed | yes: lane move test |
| R-060 | An exception lets the screening continue to spatial analysis and DFFE. | exco | S3 11:06 | agreed | yes: graph test |
| R-061 | The agent does not raise compliance issues with sales; sales is involved only after EXCO has decided. | exco | S2 56:33, 56:50 | agreed | yes: recipient test, no sales notification on a flag |
| R-062 | The environmental representative can add a deeper dive to a flag before EXCO decides. | exco | S3 13:50 | discussed | no: human step outside the agent |
| R-063 | Users get a short guide telling them to answer in the agent's thread, since replies outside it stall the process. | exco | S3 1:11:22 | discussed | no: documentation |
| R-064 | Spatial analysis and DFFE run in parallel after compliance clears. | spatial | S3 38:28, 1:06:21 | agreed (latest; see C-02) | yes: graph fan-out test |
| R-065 | Spatial analysis uses SAE's standard screening layers (national and per province) kept in SharePoint. | spatial | S3 41:49, 43:09, 44:06 | agreed | yes: layer loader test |
| R-066 | The agent works out the province from the site and screens that province plus the national layers (or runs all and marks the rest not applicable). | spatial | S3 44:08 | agreed (either option) | yes: province selection test |
| R-067 | For every layer the agent checks intersection of the site footprint with the layer's features and reports every hit (several per layer possible). | spatial | P2 47:27; S3 39:16, 49:35, 50:13 | agreed | yes: geometry test with fixture layers |
| R-068 | For buffer layers the agent draws the buffer itself at the catalogue distance and checks proximity. | spatial | S3 40:28, 42:40, 52:51 | agreed | yes: buffer test with known distances |
| R-069 | Buffer distances include a river at 100 m, a 500 m buffer (layer to confirm, likely wetland), other renewable projects within 30 km for cumulative impact, and proximity to protected areas (distance to confirm). | spatial | S3 40:47, 41:04, 46:19 | open | yes: once the catalogue values are set |
| R-070 | Layers, buffers and attribute rules come from a catalogue supplied by the environmental team; the agent never chooses a distance or rule itself. | spatial | S3 45:48, 52:34, 52:51 | agreed | yes: catalogue-driven test |
| R-071 | The analysis covers the footprint itself plus each layer's buffer distance, not a fixed radius around the site. | spatial | S3 45:33 | agreed | yes: geometry test |
| R-072 | For each hit the agent records the attribute values that matter, for example which biodiversity area (CBA, ESA, degraded), river name and degree of modification. | spatial | S3 44:28, 49:35, 51:30 | agreed | yes: attribute extraction test |
| R-073 | The risk of each hit is rated by the team's attribute rules (for example CBA high, degraded negligible). | spatial | S3 53:28 | agreed in principle (rules open) | yes: once the rules exist |
| R-074 | The agent writes a spatial findings document: yes or no per layer with the attribute and risk. | spatial | S3 54:14, 56:25 | agreed | yes: document content test |
| R-075 | Spatial findings populate the screening checklist and the Appendix B trigger lists; a triggered environmental authorisation feeds back into the main checklist. | spatial | S3 54:27, 55:11 | agreed | yes: once the trigger lists exist |
| R-076 | Spatial findings drive the triggered legislative requirements (assessments, permits). | spatial | P2 29:23; S2 57:28; S3 55:29 | agreed | partly: mapping table testable once defined |
| R-077 | High-risk spatial findings are flagged as the focus of an on-site investigation or fatal flaw assessment, not as a no-go. | spatial | S3 56:51, 58:23 | agreed (latest; see C-16) | yes: risk-to-recommendation test |
| R-078 | A spatial finding never stops the screening; the process continues and the findings go into the final report. | spatial | S3 1:06:01, 1:12:52 | agreed | yes: graph test |
| R-079 | The spatial process is standardised and identical on every screening, defined as instructions rather than left to the model, and stays human-checkable. | spatial | S2 52:21, 53:39, 54:19 | agreed | yes: determinism test, same input gives same output |
| R-080 | The spatial output shows its reasoning path: which layer was read, which buffer applied, what was found. | spatial | D3 1:15:09 | discussed | yes: trace content test |
| R-081 | The site geometry is accepted as KML/KMZ or shapefile. | spatial | P2 25:41; S3 50:59 | agreed | yes: parser test |
| R-082 | For rooftop screenings the ground-based layers are marked not applicable. | spatial | P2 52:31; S2 39:51 | discussed (which layers: open) | yes: once the rule is defined |
| R-083 | The checks cover at least CBAs, aquatic areas of concern, drainage areas, dams, wetlands and wetland proximity, protected areas, vegetation type, endangered vegetation, biome and fire risk, strategic water areas, Ramsar sites, EMF, REDZ, grid corridors, cumulative projects and nearby industry or mining. | spatial | P2 47:27, 50:28, 51:16 | discussed | yes: catalogue coverage test |
| R-084 | Layers and rules can be updated as new data arrives; the first version is programmed, a settings screen comes later. | spatial | S3 1:03:29, 1:03:49, 1:05:52 | agreed (v1 hardcoded) | partly: catalogue reload testable; settings screen not built |
| R-085 | The spatial layers (about 7 GB) are available to the app on Azure Files. | spatial | S3 1:36:42 | agreed | yes: integration test against the mount |
| R-086 | Spatial and DFFE findings are cross-referenced: DFFE has no buffers so GIS proximity can raise risk, DFFE has layers SAE lacks, and SAE data can explain a DFFE rating. | spatial | P2 30:06, 31:42; D3 1:19:00 | discussed | partly: data passing testable, interpretation is not |
| R-087 | The report includes map images of relevant layers with the footprint and buffer. | spatial | D3 1:44:17, 1:45:15 | discussed | partly: image generation testable, visual check is not |
| R-088 | Imagery (for example Google Earth) is used to check whether a mapped wetland is really a wetland. | spatial | S3 59:04, 1:00:57, 1:03:05 | nice-to-have | no: not in scope of the first version |
| R-089 | Historical imagery is used to check whether a building is older than 60 years (heritage trigger). | spatial | S3 59:56, 1:01:33 | nice-to-have | no: not in scope of the first version |
| R-090 | A QGIS model export (spreadsheet of intersections and attributes) can be used as a cross-check. | spatial | S3 1:04:16, 1:05:01 | nice-to-have | partly: comparison testable if the export exists |
| R-091 | The agent proposes alternative site placements with reasons when given a full land portion. | spatial | P2 03:48, 03:58, 05:03 | nice-to-have | no: explicitly not for the first version |
| R-092 | DFFE screening runs only for ground-mount projects. | dffe | S2 39:51, 53:53 | agreed | yes: graph routing test |
| R-093 | The DFFE screening report for the site's KML/KMZ is obtained for the interpreter (by the agent from the DFFE tool, or uploaded by the user). | dffe | P2 26:34, 42:28; D3 38:29; S2 28:44; S3 1:29:19 | open (see C-10) | partly: the PDF ingestion path is testable; website automation is undecided |
| R-094 | The DFFE interpreter extracts the sensitivity ratings per theme (high, medium, low), intersected areas and strategic plans, required specialist assessments and evidence quotes, mapped to the report sections. | dffe | P2 40:05; D3 1:18:58 | discussed (design in session 4) | yes: parser test on a sample DFFE PDF |
| R-095 | After the specialists finish, a fact-checker reviews all findings before the report is composed. | factcheck | D3 1:27:35; S2 57:07; S3 1:06:41 | agreed (detail in session 4) | yes: graph ordering test |
| R-096 | The fact-checker verifies that every claim has a source and that the source supports it. | factcheck | S2 1:03:12; D3 1:27:35, 1:33:22 | agreed | partly: source presence testable; support check is model judgement |
| R-097 | The fact-checker flags low-confidence and contradicting claims and asks the responsible person, returning verified claims, flagged claims, confidence and questions. | factcheck | D3 1:27:35, 1:31:50, 1:33:22 | discussed | yes: output schema and routing test |
| R-098 | Agents state uncertainty instead of inventing facts. | factcheck | P2 59:35; D3 1:24:24 | discussed | no: model behaviour; needs an evaluation set, not a unit test |
| R-099 | The fact-checker checks against a list of things that must never happen and known hallucination patterns. | factcheck | D3 30:35, 1:27:35 | discussed | partly: rule list testable once written |
| R-100 | A separate holistic QA/interpretation step checks whether the facts together make sense before reporting. | factcheck | D3 1:29:15, 1:37:14 | open (see C-12) | no: not in the current design |
| R-101 | The report composer fills SAE's screening report template and saves it in the SharePoint folder. | report | P2 57:27; D3 1:42:27; S2 58:05 | agreed | yes: document generation test |
| R-102 | The report has a consolidation section: KYC findings, spatial findings, a risk summary (high, medium, low) and the triggered legislative requirements. | report | S2 57:28 | agreed | yes: section presence test |
| R-103 | The report gives a go, conditional go or no-go recommendation. | report | P2 52:57; D3 10:10; S2 1:03:12 | agreed | yes: verdict field test |
| R-104 | The report covers the template sections: project details, categorisation, SAE and funder exclusions, sanctions, litigation or E&S non-compliance, Equator Principles category, strategic planning, existing approvals, cumulative projects, nearby industry, DFFE ratings, own sensitivities, IFC performance standards, social, risk ratings per category and required approvals. | report | P2 50:28, 51:16, 52:57 | discussed | yes: section presence test |
| R-105 | A final report is always produced, even when negative, with the full checklist completed (except when EXCO stops the screening). | report | P2 46:10; S3 1:12:52 | agreed | yes: graph test |
| R-106 | The compliance and KYC document is linked as an annex, not copied into the main report. | report | S3 23:05 | agreed | yes: report content test |
| R-107 | The report is produced as a Word document, plus a structured machine-readable output. | report | D3 20:38, 38:29 | discussed | yes: output format test |
| R-108 | The report composer uses example past reports as style reference. | report | D3 1:42:27 | discussed | no: style quality |
| R-109 | Audience-specific outputs (sales summary, stakeholder view) or an interactive report are offered. | report | D3 1:46:31, 1:49:53, 1:51:12 | nice-to-have | partly: once specified |
| R-110 | Land screening (title deeds, restrictive conditions) is part of the screening. | report | P2 27:15; D3 10:10, 14:29 | open | no: not designed in any session |
| R-111 | When the screening is finalised, the requester gets a summary of the outcome: what to include in costing, the high risks, or why it is a no-go. | delivery | S2 26:55, 58:17 | agreed | yes: summary content and send test |
| R-112 | On completion the Monday item gets the verdict and the report link and moves to the done lane. | delivery | D3 41:42, 1:00:35; S2 58:17 | agreed | yes: mocked Monday test |
| R-113 | The Kanban lanes follow the process: request received, environmental rep assigned, requirements checked, planning, approval, delegation and specialist work, flagged, finished. | delivery | S2 14:08, 32:18 | agreed (exact lanes open) | yes: board setup script test |
| R-114 | The agent moves the card between lanes itself as it progresses. | delivery | S2 32:48, 33:18 | agreed | yes: mocked Monday test |
| R-115 | The agent writes progress updates into the Monday item (what it did, what it received). | delivery | S2 33:26 | agreed | yes: mocked Monday test |
| R-116 | One central overview shows every screening and its live status. | delivery | S2 17:08, 1:03:12; P2 1:04:12 | agreed | partly: board state testable, the overview is Monday UI |
| R-117 | A setup script creates the new Monday Kanban board and intake form, copying the existing board structure plus the fields the system needs. | delivery | S2 1:38:22, 1:40:34, 1:50:56; S3 1:41:16 | agreed | yes: dry-run test of the script |
| R-118 | A dashboard shows aggregate figures for ESG and funder reporting (number of no-gos, projects within proximity of features, yearly summary). | delivery | P2 1:04:53, 1:05:34; D3 1:52:13 | nice-to-have | partly: aggregation testable once built |
| R-119 | Previously cleared clients are re-checked once a week and the team is told about new developments. | monitoring | S3 28:32, 29:24, 30:19 | agreed | yes: scheduler test with a fake clock |
| R-120 | Only items with a "monitor: yes" flag on the Monday item are re-checked. | monitoring | S3 31:01, 31:21 | agreed | yes: filter test |
| R-121 | Monitoring stops for a client when the proposal is lost or the client is not pursued. | monitoring | S3 30:39 | agreed | yes: filter test |
| R-122 | Whether SearchWorks itself alerts on screened companies (as DocFox did) is checked and used if available. | monitoring | S3 28:32 | open | no: depends on vendor capability |
| R-123 | Personal information used for KYC (for example ID numbers of private individuals) stays with the compliance and KYC agent and is not passed to other agents. | privacy | S3 33:23, 34:23 | agreed | yes: state test that other nodes only receive the verdict and link |
| R-124 | Downstream consumers (for example a proposal step) receive only a purpose-limited summary, not the full KYC detail. | privacy | D3 30:35 | discussed | yes: output filter test |
| R-125 | The customer is told that automated background (KYC) checks are run and the consent is documented. | privacy | S3 34:13, 34:38, 36:27 | agreed | no: sales process |
| R-126 | The KYC personal data handling is recorded in the governance register. | privacy | S3 35:06 | agreed | no: documentation |
| R-127 | All AI processing runs inside SAE's own Azure tenant, not a public AI service. | privacy | S3 36:05, 36:58 | agreed | partly: configuration test that only tenant endpoints are used |
| R-128 | The model region respects data residency (South Africa region was assumed; Claude is not offered there). | privacy | D3 35:22; S3 1:29:41 | open (see C-15) | partly: region configuration test |
| R-129 | Gabby's brain dumps are processed in the tenant (Azure AI, script in the container app) to generate prompts, not sent to an external model. | privacy | S2 1:50:56 | agreed | no: one-off pipeline, organisational |
| R-130 | Personal data does not appear in Slack messages, Monday notes or logs. | privacy | board/tech plan only | open | yes: log and payload scrubbing test |
| R-131 | Every step is logged and every claim sourced, so a run is auditable and defendable to funders, regulators and the investment committee. | audit | P2 17:38; D3 11:37; S2 1:03:12 | agreed | yes: audit log completeness test per node |
| R-132 | An audit or decision log of the run is saved next to the report in the SharePoint folder. | audit | P2 57:27; D3 41:42 | discussed | yes: document creation test |
| R-133 | A governance register lists the agents built and the governance decisions (human-in-the-loop points); a decision record is kept after each session. | audit | S2 1:01:03, 1:02:13, 1:03:12, 1:09:53 | agreed | no: documentation |
| R-134 | The agent drafts and the human decides: no final go or no-go, exception or assignment is taken by the agent. | audit | S2 02:15; P2 57:27 | agreed | partly: absence of decision writes testable |
| R-135 | Monday is connected through an OAuth app (client id and secret) authorised once by a person with board access, with token refresh. | integration | S3 1:17:20, 1:21:49, 1:25:41 | agreed (latest; see C-11) | yes: OAuth flow and refresh test with mocks |
| R-136 | A Monday webhook on a new item calls the coordinator API, and webhooks are verified with the signing secret. | integration | S2 1:24:14; S3 1:24:01, 1:32:43 | agreed | yes: webhook signature test |
| R-137 | The Monday client can fetch an item, move it to a group, add a comment or tag, and set a status. | integration | S3 1:33:01, 1:47:11 | agreed | yes: client test with mocked HTTP |
| R-138 | The Monday client uses its own HTTP client with explicit timeouts (the SDK can hang indefinitely). | integration | S3 1:24:32, 1:24:48 | agreed | yes: timeout test |
| R-139 | The Monday integration is swappable (Microsoft Forms or Dynamics later) without changing the business logic. | integration | S2 13:07, 16:21, 22:40 | agreed | yes: interface or contract test with a second adapter |
| R-140 | SharePoint is accessed through Microsoft Graph with an app registration and service principal that can create folders and create and read documents. | integration | S2 1:24:14, 1:35:17, 1:36:03 | agreed | yes: mocked Graph tests |
| R-141 | SharePoint access is scoped to the screening site only, after confirming the site holds only screenings. | integration | S2 1:36:09, 1:36:50, 1:37:10 | open | partly: scope is tenant configuration |
| R-142 | A Slack app posts in the EXCO channel and reads replies in the thread. | integration | S3 25:18, 1:33:12 | agreed | yes: mocked Slack API test |
| R-143 | The agent does not run a mailbox; outbound notices go out as no-reply or via Monday. | integration | S2 1:26:34, 1:28:40, 1:29:45 | discussed | yes: no inbound mail handler exists |
| R-144 | There is one connector per external system (Monday, SharePoint, DFFE, SearchWorks, QGIS, Slack, auth) and the graph nodes call thin wrappers. | integration | S3 1:28:58, 1:39:53, 1:40:31 | agreed | partly: structural, checkable by import tests |
| R-145 | Each specialist has its own LangGraph and the coordinator delegates to them. | integration | S3 1:41:04 | agreed | yes: graph composition test |
| R-146 | Prompts are kept separate from code. | integration | S3 1:39:53 | agreed | yes: static check |
| R-147 | The coordinator is a FastAPI service on an Azure Container App, deployed by an Azure DevOps CI/CD pipeline. | ops | S2 1:21:17; S3 1:28:25 | agreed | partly: API tests yes; deployment is pipeline config |
| R-148 | Secrets (Monday client secret and signing key, Slack and SearchWorks credentials) live in Azure Key Vault. | ops | S2 1:38:22, 1:50:19; S3 1:24:01 | agreed | partly: config test that no secret is in code |
| R-149 | Spending has hard caps: a subscription budget and limits per department and per app. | ops | P2 1:18:17; S2 1:20:49; S3 1:36:08, 1:37:47 | agreed | no: Azure configuration |
| R-150 | The model is configurable (Claude via Foundry, with an Azure OpenAI model as fallback). | ops | S3 1:29:41, 1:32:08 | agreed | yes: config test |
| R-151 | Agent state is persisted so the plan-approval and EXCO waits survive restarts. | ops | S3 1:32:34; tech plan | discussed | yes: checkpointer resume test |
| R-152 | Failures surface as a comment on the Monday item so no failure is silent. | ops | board/tech plan only | open | yes: error path test |
| R-153 | The code stays simple enough for a team that is not mainly Python developers. | ops | S3 1:49:55 | discussed | no: maintainability judgement |
| R-154 | First version (definition of done for 17 November): the board and its webhook work, a filled-in form starts the coordinator, which checks the request and produces the plan. | ops | S3 1:58:01, 1:58:42 | agreed | yes: end-to-end test with mocks |
| R-155 | A screening goes from about seven days to about one, and capacity from about five to fifteen or more screenings a week. | ops | P2 43:05; D3 10:10; S2 1:03:12 | agreed (target) | no: business outcome |

## Conflicts between meetings

| # | Topic | Earlier position | Later position | Latest |
|---|---|---|---|---|
| C-01 | Build platform | Copilot Studio orchestrator and sub-agents with a custom API (K0 48:50; P2 1:09:04; D3 41:42) | LangGraph and FastAPI on an Azure Container App (S2 1:13:41; S3 1:28:25) | S3, LangGraph |
| C-02 | Order of checks | Intake first, then spatial, DFFE and compliance in parallel (D3 27:05, 38:29) | Compliance and KYC first and gating, then spatial and DFFE in parallel (S2 43:46; S3 10:27, 38:20) | S3 |
| C-03 | Channel for missing information | Notify the rep by email with the environmental rep in cc (S2 29:34, 30:05, 58:17) | Avoid email; communicate through Monday tags which fan out to Slack and email (S2 1:27:23, 1:28:40, 1:29:45) | open: the S3 recap (08:35) says "notify automatically" without naming the channel |
| C-04 | Plan approval | Approval via Slack (D3 38:29, 52:29) | Word plan in SharePoint plus Monday note tagging the rep, approval there (S2 48:02; S3 10:00) | S3, Monday |
| C-05 | Questions during a run | Microsoft Teams, reduce Slack (P2 1:00:33) | Slack (D3); Monday for the rep and Slack for EXCO (S3 24:08) | S3 |
| C-06 | Is KYC always run | Exclusion always, KYC only if needed (S2 48:02) | Both exclusion and KYC always, as two items (S3 12:39) | S3. The board (CK-12, ADR-03) and tech plan still say "KYC if needed" |
| C-07 | Who gets a compliance flag | Tag the environmental rep and the sales rep (S2 46:56, 56:02) | EXCO via Rethabile, not sales (S2 56:33); then the existing EXCO Slack channel with the decision in the thread (S3 24:08, 1:09:09) | S3 |
| C-08 | KYC evidence | SearchWorks or DocFox plus independent online research, both (D3 1:20:02, 1:23:41) | SearchWorks is the KYC check; online research only clarifies exclusions (S3 18:19, 21:50); DocFox ended June (D3 1:22:10) | S3 |
| C-09 | Does anything stop the run | Never stop; always complete the whole checklist (P2 46:10) | A KYC or exclusion "no" from EXCO is a hard stop; spatial findings never stop (S2 55:33; S3 1:12:52) | S3 |
| C-10 | DFFE input | The user exports the DFFE PDF and uploads it (P2 42:28; D3 38:29) | The agent runs the DFFE tool on the website through a connector (S2 28:44; S3 1:29:19) | open: DFFE interpreter is scheduled for session 4 |
| C-11 | Monday authentication | Monday API key in Key Vault via a service account (S2 1:38:22) | OAuth app, authorised once by a person (S3 1:17:20) | S3. Board ADR-18 and ADR-20 still mention the API key |
| C-12 | Agent line-up | Separate intake agent and, later, an eighth holistic QA agent (D3 20:38, 1:37:14) | Coordinator plus six specialists; intake folded into the initial intake (S2 02:15, 38:21) | S2/S3 |
| C-13 | Trigger | User puts files in a SharePoint folder and creates a Monday task with the link; Power Automate triggers (P2 44:28; D3 38:29) | Form submission creates the item, a Monday webhook calls the API; assignment starts provisioning and the agent creates the folder (S2 31:13, 1:24:14; S3 09:06, 1:32:43) | S3 |
| C-14 | Assignment | Rotational auto-assignment proposed (S2 35:08) | Human assignment in the daily huddle (S2 36:17, 37:38; S3 08:35; also D3 1:06:20) | S3, human. The board (US-13, ADR-12, PROCESS step 4) and tech plan feature 3 and node `assign.py` say auto-assign: they do not match the meetings |
| C-15 | Model and data residency | Data stays in the South Africa region, Claude via Microsoft (D3 35:22) | Claude is not offered in South Africa; resources may move to Sweden Central or use a GPT model (S3 1:29:41, 1:32:08) | open |
| C-16 | High-risk spatial findings | A lane "on-site investigation needed" that waits for the rep (S3 58:01) | SAE does not do the site visit; flag as high risk and continue (S3 58:23, 1:06:01) | S3, no blocking lane |
| C-17 | Project scope | Screening system parked during the Copilot training (2026-05-22 1:40:21; 2026-06-12 45:12, "phase two") | Screening agent build restarted with Geoff (S2, S3) | S2/S3 |
| C-18 | Communication hub | Monday is the single hub, no separate Slack integration (S2 1:29:45; board ADR-15) | Direct Slack integration for EXCO flags (S3 25:18, 1:33:12) | S3. ADR-15 text is outdated |

## Notes on the cross-check sources

- The board and the tech plan state auto-assignment as agreed (US-13, ADR-12, feature 3, `assign.py`). The meetings agreed human assignment. Tests built from the board would test the wrong behaviour.
- The board and tech plan keep "KYC if needed" (ADR-03, CK-12, the LangGraph `kyc_needed` branch). The latest meeting says KYC always runs.
- The board lists the 500 m buffer as "wetland"; the transcript says "within 500 meters of a width", which is most likely a transcription error. It needs confirming.
- R-043, R-051, R-130 and R-152 come only from the board or tech plan and were not stated in any meeting.
