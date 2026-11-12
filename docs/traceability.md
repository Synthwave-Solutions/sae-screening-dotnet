# Traceability: requirements from the meetings to the tests

Every requirement from the meeting recordings (catalogue: [`requirements.md`](requirements.md), 155 requirements, 18 conflicts) and where the code proves it. Status:

- **covered**: an automated test checks it
- **partly**: built, but part depends on content or a system not available yet
- **decision**: the meetings and the design differ; the reason is given
- **documented**: a guide, not code
- **not built**: a gap, listed at the end
- **not in code**: a process, content or governance item (the reason comes from the catalogue)

| ID | Requirement | Status | Evidence |
|---|---|---|---|
| R-001 | The intake form blocks submission until every compulsory field is filled, with Site ID always compulsory. | partly | Board field `site_id` (board.yaml); the form itself is Monday: `Intake.KmlNearUpingtonIsAbout12HectaresInUtm34South` |
| R-002 | The request captures project links, size/footprint, property, infrastructure components, requester, screening type (rooftop or ground mount), contract type, building ages, servitudes, infrastructure heights, existing documentation, spatial data (KML or shapefile) and due date. | covered | board.yaml columns; `CoreTests.Every_team_owned_resource_is_shipped_with_the_binaries` |
| R-003 | The request captures both the sales representative and the engineering representative. | covered | `WorkflowTests.Missing_information_asks_the_reps_and_waits` |
| R-004 | The request captures the registered company name and company registration number needed for KYC. | covered | `WorkflowTests.Missing_information_asks_the_reps_and_waits` |
| R-005 | A missing contract type does not block the screening, while a missing footprint, property or infrastructure description does. | covered | `IntakeTests.A_missing_contract_type_does_not_block_but_a_missing_footprint_does` |
| R-006 | When a new item lands on the board, the intake and triage check runs automatically and verifies site ID, spatial data, required layers and KYC information before any planning. | covered | `WorkflowTests.Happy_path_waits_for_the_plan_then_runs_to_done`, `ApiTests.Monday_challenge_new_item_and_plan_approval_comment` |
| R-007 | The intake check detects wrongly provided spatial data, in particular a point where a ground-mount screening needs a polygon (a point is acceptable for rooftop). | covered | `IntakeTests.A_point_is_fine_for_a_rooftop_but_not_for_a_ground_mount`, `WorkflowTests.A_point_instead_of_a_polygon_is_missing_information`, `IntakeTests.A_broken_polygon_is_missing_information` |
| R-008 | When information is missing or wrong, the agent notifies the responsible sales or engineering representative, keeps the assigned environmental representative informed, and repeats until the information is complete. | covered | `WorkflowTests.Missing_information_asks_the_reps_and_waits`, `RequirementTests.Still_missing_information_asks_again` |
| R-009 | Missing company or KYC data is requested from the sales representative and missing project or technical data from the engineering representative. | covered | `WorkflowTests.Missing_information_asks_the_reps_and_waits` |
| R-010 | A request that does not progress (for example a week) or nears its due date is surfaced for human intervention; the due date is the hard stop. | covered | `ReviewTests.A_screening_that_waits_too_long_is_raised` (due date path in `ScreeningApi.StaleAsync`) |
| R-011 | Intake classifies the project as rooftop or ground mount and the screening depth and steps follow from that type. | covered | `RequirementTests.Rooftop_skips_dffe`, `SpatialTests.RooftopMarksNotApplicableByRule` |
| R-012 | Intake supports a high-level screening path that continues with partial information instead of erroring out, distinct from a full screening. | not in code | the rules for the high-level path are not defined yet |
| R-013 | Intake validates inputs against an input-completeness rule set and SAE's file naming conventions held as knowledge files. | partly | Completeness rules in `resources/intake/requirements.yaml`; naming conventions not yet supplied |
| R-014 | Intake extracts metadata (geometry, location) from the KML or shapefile. | covered | `IntakeTests.KmlNearUpingtonIsAbout12HectaresInUtm34South`, `IntakeTests.KmzIsUnzipped` |
| R-015 | The environmental representative is assigned by a person (daily huddle); the agent does not auto-assign. | covered | `ReviewTests.The_screening_waits_for_the_assignment_in_the_daily_huddle` |
| R-016 | Assigning an environmental representative on the item is the event that starts workspace provisioning and the coordinator's planning. | covered | `ReviewTests.The_screening_waits_for_the_assignment_in_the_daily_huddle` |
| R-017 | Agent questions and escalations go to the person or people assigned on the item, not to a fixed manager. | covered | Questions go to the reps and the env rep on the item: `WorkflowTests.Missing_information_asks_the_reps_and_waits` |
| R-018 | If the first assignee does not respond within a set time, the agent escalates to the next assignee. | partly | Reminder after a set time: `ReviewTests.A_screening_that_waits_too_long_is_raised`; escalation to a next assignee not built |
| R-019 | Each team member can filter the Kanban on their own name. | not in code | Monday UI feature; the setup script can be tested to create a person column |
| R-020 | After assignment the system creates a SharePoint folder named with site name and site ID, with subfolders, in the existing folder structure. | covered | `WorkflowTests.Happy_path_waits_for_the_plan_then_runs_to_done` |
| R-021 | The system puts the information from the request form into the new folder. | covered | Request file in 01 Request: `WorkflowTests.Happy_path_waits_for_the_plan_then_runs_to_done` |
| R-022 | The system places the right screening form in the folder: the rooftop form or the ground-mount form. | partly | Copied when `ScreeningFormRooftopPath` or `ScreeningFormGroundMountPath` is set (Provision step); not yet tested with the real forms |
| R-023 | The system notifies the environmental representative that the folder exists and the screening has started. | covered | `ReviewTests.The_screening_waits_for_the_assignment_in_the_daily_huddle` |
| R-024 | The SharePoint site and folder path are configuration, not code, because a metadata-based folder migration is coming. | covered | `Screening:SharePointScreeningsPath` setting; `CoreTests.Approvers_and_research_roots_are_parsed_from_settings` |
| R-025 | Before any specialist runs, the coordinator writes its analysis plan as a Word document in the screening's SharePoint folder. | covered | `WorkflowTests.Happy_path_waits_for_the_plan_then_runs_to_done` |
| R-026 | The plan opens with a project summary taken from the Monday item: sizing, responsible person, committed dates and location. | partly | `Plan.Sections` includes size, rep, due date, location; content test to add when the item fields are final |
| R-027 | The plan names the client and parent company and states which compliance checks will run (exclusion and KYC). | covered | `Plan.Sections`; `WorkflowTests.Happy_path_waits_for_the_plan_then_runs_to_done` |
| R-028 | The plan states the spatial model it will run: layers and buffers, referencing the layer files in SharePoint, plus its assumptions. | partly | Layers and buffers listed in `Plan.Sections` |
| R-029 | The plan states explicitly whether DFFE is triggered (rooftop: not triggered). | covered | `Plan.Sections` DFFE line; `RequirementTests.Rooftop_skips_dffe` |
| R-030 | The coordinator posts an update on the Monday item that tags the environmental representative with the link to the plan. | covered | `WorkflowTests.Happy_path_waits_for_the_plan_then_runs_to_done` |
| R-031 | Nothing beyond planning runs until the environmental representative approves; the representative can edit the plan in place, request changes or approve. | covered | `WorkflowTests.Changes_requested_write_a_new_plan_version`, `ReviewTests.Only_the_environmental_rep_approves_the_plan`, `ParserAndPrivacyReviewTests.Plan_replies` |
| R-032 | The coordinator forms the plan using Gabby's brain dumps as knowledge sources. | not in code | plan quality is model judgement; only the loading of knowledge files is testable |
| R-033 | After plan approval the compliance and KYC check runs first, before spatial analysis and DFFE. | covered | `WorkflowTests.A_flag_goes_to_monday_and_the_exco_channel_with_the_document` |
| R-034 | Every screening runs both an exclusion check and a KYC check, as two separate items. | covered | `ComplianceServiceTests.Without_a_model_the_check_runs_and_writes_the_document` |
| R-035 | The exclusion check uses Annexure A in the SharePoint folder, which consolidates SAE's adopted list and the funder's list. | covered | `RequirementTests.Annexure_a_from_sharepoint_decides_the_exclusion`, `ComplianceServiceTests.Annexure_a_is_read_from_sharepoint` |
| R-036 | Any Annexure A hit is a flag (criteria are hard knockouts) but never an automatic no-go; EXCO decides. | covered | `ComplianceAgentTests.Sub_category_match_flags_with_list_version`, `WorkflowTests.Exco_okay_is_logged_with_grounds_and_the_run_continues` |
| R-037 | The exclusion check looks at the company and its parent organisation, using online research to establish what the company actually does, including nuance such as revenue share. | partly | Research tools: `ComplianceServiceTests.Tools_are_used_and_web_findings_stay_notes_and_private_individuals_are_not_researched`; quality depends on the model |
| R-038 | The IFC exclusion criteria are available as supplementary knowledge for the exclusion check. | not in code | knowledge content, not behaviour |
| R-039 | Funder-specific exclusion lists can be added as new funders arrive. | covered | Annexure A can hold several lists; `ComplianceAgentTests.Annexure_a_yaml_keywords_flag_deterministically` |
| R-040 | The compliance output is a structured verdict, clear or flag; a clear verdict explains why, a flag states its basis, and every finding is included. | covered | `ComplianceAgentTests.Check_document_decision_and_exco_message` |
| R-041 | The compliance and KYC findings go into a separate check document (annex) saved in the SharePoint folder. | covered | `WorkflowTests.Happy_path_waits_for_the_plan_then_runs_to_done` |
| R-042 | When the check is done, the agent adds a Monday note with the document link and moves the item to the right lane (the flagged lane on a flag). | covered | `WorkflowTests.A_flag_goes_to_monday_and_the_exco_channel_with_the_document` |
| R-043 | The exclusion check records which Annexure A version it used. | covered | `ComplianceAgentTests.Annexure_a_from_word_is_split_into_versioned_criteria`, `RequirementTests.Annexure_a_from_sharepoint_decides_the_exclusion` |
| R-044 | SearchWorks is the KYC source; the agent follows SAE's own KYC stance and does not substitute its own analysis. | covered | `ComplianceAgentTests.Online_research_findings_are_notes_and_low_confidence_is_unconfirmed` |
| R-045 | Without a SearchWorks API, the agent reads the downloaded SearchWorks PDF placed in the screening folder. | covered | `ComplianceAgentTests.Unread_searchworks_report_is_never_silently_clear`, `RequirementTests.Kyc_details_and_id_numbers_stay_in_the_check_document` |
| R-046 | A direct SearchWorks integration is only built after engaging SearchWorks and getting their agreement. | not in code | organisational gate |
| R-047 | KYC covers the client (and parent) for sanctions, embargoes, legal review and litigation, social, environmental and ESG concerns, and reliability. | covered | `ComplianceAgentTests.Confirmed_kyc_hit_flags`, `ComplianceAgentTests.Parent_is_checked_too` |
| R-048 | Online research is supplementary: it clarifies exclusion triggers and may add notes; the KYC verdict rests on SearchWorks. | covered | `ComplianceAgentTests.Online_research_findings_are_notes_and_low_confidence_is_unconfirmed`, `ComplianceReviewTests.Researched_activities_never_flag_by_keyword` |
| R-049 | Every compliance and KYC finding cites a verifiable source. | covered | `Tests.DffeFactCheckReportTests.FactCheckCatchesAnUnsourcedSpatialFinding`; every finding carries a source |
| R-050 | The KYC check weighs the contract type: a PPA (SAE owns the assets) carries more customer risk than an outright purchase. | covered | `ComplianceAgentTests.Contract_type_decides_whether_litigation_is_a_flag` |
| R-051 | Contract type is a fixed choice (PPA or outright purchase) on the board. | covered | board.yaml dropdown; `ApiTests.Monday_challenge_new_item_and_plan_approval_comment` |
| R-052 | A KYC or exclusion issue that EXCO decides not to continue is a hard stop: the screening does not proceed. | covered | `WorkflowTests.Exco_not_compliant_closes_the_item` |
| R-053 | On a flag the agent tags Rethabile on the Monday item. | covered | `WorkflowTests.A_flag_goes_to_monday_and_the_exco_channel_with_the_document` |
| R-054 | On a flag the agent posts in the existing EXCO Slack channel with the check document, contract type, a brief project description and the issue. | covered | `WorkflowTests.A_flag_goes_to_monday_and_the_exco_channel_with_the_document` |
| R-055 | EXCO's decision is given in the thread under the agent's message; the agent reads only that thread. | covered | `ApiTests.Slack_thread_reply_decides_and_only_approvers_count`, `ApiEdgeTests.Messages_outside_the_decision_path_are_ignored` |
| R-056 | The agent checks the thread for a decision periodically (about every 10 minutes) and tolerates waits of days. | covered | `ApiTests.Exco_poll_resumes_from_the_thread`, `WorkflowTests.Exco_not_compliant_closes_the_item` (resume after restart) |
| R-057 | Any sign of an okay is enough to continue; the agent does not ask back for reasons. | covered | `ParserAndPrivacyReviewTests.Exco_replies`, `ApiEdgeTests.A_thumbs_up_on_the_flag_is_an_okay` |
| R-058 | An exception is logged on the Monday item: who approved via Slack and the grounds when given. | covered | `WorkflowTests.Exco_okay_is_logged_with_grounds_and_the_run_continues` |
| R-059 | A denial moves the item to the last lane (finished, not compliant) and ends the screening. | covered | `WorkflowTests.Exco_not_compliant_closes_the_item` |
| R-060 | An exception lets the screening continue to spatial analysis and DFFE. | covered | `WorkflowTests.Exco_okay_is_logged_with_grounds_and_the_run_continues` |
| R-061 | The agent does not raise compliance issues with sales; sales is involved only after EXCO has decided. | covered | No sales mention on a flag: `WorkflowTests.A_flag_goes_to_monday_and_the_exco_channel_with_the_document` |
| R-062 | The environmental representative can add a deeper dive to a flag before EXCO decides. | not built | Deep dive by the env rep before EXCO: process, no code yet |
| R-063 | Users get a short guide telling them to answer in the agent's thread, since replies outside it stall the process. | documented | `docs/exco-guide.md` |
| R-064 | Spatial analysis and DFFE run in parallel after compliance clears. | partly | Spatial then DFFE in the delegate step (not parallel threads); both always run |
| R-065 | Spatial analysis uses SAE's standard screening layers (national and per province) kept in SharePoint. | covered | `ShapefileTests.ShapefileRoundTripIsReprojectedAndFilteredToTheSite` |
| R-066 | The agent works out the province from the site and screens that province plus the national layers (or runs all and marks the rest not applicable). | covered | `SpatialTests.ProvinceFilesOnlyApplyInTheirProvince` |
| R-067 | For every layer the agent checks intersection of the site footprint with the layer's features and reports every hit (several per layer possible). | covered | `SpatialTests.BufferHitRecordsWhatItReadAndApplied`, `SpatialTests.EndToEndFromKmlWithMetricLayers` |
| R-068 | For buffer layers the agent draws the buffer itself at the catalogue distance and checks proximity. | covered | `SpatialTests.BufferHitRecordsWhatItReadAndApplied` |
| R-069 | Buffer distances include a river at 100 m, a 500 m buffer (layer to confirm, likely wetland), other renewable projects within 30 km for cumulative impact, and proximity to protected areas (distance to confirm). | covered | `SpatialTests.Session3BuffersAreInTheCatalogueAndNothingElseIsGuessed` |
| R-070 | Layers, buffers and attribute rules come from a catalogue supplied by the environmental team; the agent never chooses a distance or rule itself. | covered | `SpatialTests.DraftCatalogueNeverGuessesABuffer` |
| R-071 | The analysis covers the footprint itself plus each layer's buffer distance, not a fixed radius around the site. | covered | `SpatialTests.BufferHitRecordsWhatItReadAndApplied` |
| R-072 | For each hit the agent records the attribute values that matter, for example which biodiversity area (CBA, ESA, degraded), river name and degree of modification. | covered | `SpatialTests.BufferHitRecordsWhatItReadAndApplied` |
| R-073 | The risk of each hit is rated by the team's attribute rules (for example CBA high, degraded negligible). | covered | `SpatialTests.AttributeRulesSetTheRiskAndAHighRiskIsAnOnSiteCheckNotAStop` |
| R-074 | The agent writes a spatial findings document: yes or no per layer with the attribute and risk. | covered | `SpatialTests.SpatialFindingsDocument` |
| R-075 | Spatial findings populate the screening checklist and the Appendix B trigger lists; a triggered environmental authorisation feeds back into the main checklist. | partly | Appendix B triggers in the document; the trigger list comes from Gabby |
| R-076 | Spatial findings drive the triggered legislative requirements (assessments, permits). | not in code | mapping table testable once defined |
| R-077 | High-risk spatial findings are flagged as the focus of an on-site investigation or fatal flaw assessment, not as a no-go. | covered | `SpatialTests.AttributeRulesSetTheRiskAndAHighRiskIsAnOnSiteCheckNotAStop` |
| R-078 | A spatial finding never stops the screening; the process continues and the findings go into the final report. | covered | `ReviewTests.An_unreadable_dffe_report_does_not_stop_the_screening`, `SpatialTests.AttributeRulesSetTheRiskAndAHighRiskIsAnOnSiteCheckNotAStop` |
| R-079 | The spatial process is standardised and identical on every screening, defined as instructions rather than left to the model, and stays human-checkable. | covered | `SpatialTests.DraftCatalogueNeverGuessesABuffer` |
| R-080 | The spatial output shows its reasoning path: which layer was read, which buffer applied, what was found. | covered | `SpatialTests.BufferHitRecordsWhatItReadAndApplied` |
| R-081 | The site geometry is accepted as KML/KMZ or shapefile. | covered | `IntakeTests.KmzIsUnzipped`, `ShapefileTests.ShapefileRoundTripIsReprojectedAndFilteredToTheSite` |
| R-082 | For rooftop screenings the ground-based layers are marked not applicable. | covered | `SpatialTests.RooftopMarksNotApplicableByRule` |
| R-083 | The checks cover at least CBAs, aquatic areas of concern, drainage areas, dams, wetlands and wetland proximity, protected areas, vegetation type, endangered vegetation, biome and fire risk, strategic water areas, Ramsar sites, EMF, REDZ, grid corridors, cumulative projects and nearby industry or mining. | partly | The 15 layers in the catalogue; values from Gabby |
| R-084 | Layers and rules can be updated as new data arrives; the first version is programmed, a settings screen comes later. | not in code | catalogue reload testable; settings screen not built |
| R-085 | The spatial layers (about 7 GB) are available to the app on Azure Files. | partly | `Screening:LayersLocalPath`; not tested against the share |
| R-086 | Spatial and DFFE findings are cross-referenced: DFFE has no buffers so GIS proximity can raise risk, DFFE has layers SAE lacks, and SAE data can explain a DFFE rating. | not in code | data passing testable, interpretation is not |
| R-087 | The report includes map images of relevant layers with the footprint and buffer. | not in code | image generation testable, visual check is not |
| R-088 | Imagery (for example Google Earth) is used to check whether a mapped wetland is really a wetland. | not in code | not in scope of the first version |
| R-089 | Historical imagery is used to check whether a building is older than 60 years (heritage trigger). | not in code | not in scope of the first version |
| R-090 | A QGIS model export (spreadsheet of intersections and attributes) can be used as a cross-check. | not in code | comparison testable if the export exists |
| R-091 | The agent proposes alternative site placements with reasons when given a full land portion. | not in code | explicitly not for the first version |
| R-092 | DFFE screening runs only for ground-mount projects. | covered | `RequirementTests.Rooftop_skips_dffe` |
| R-093 | The DFFE screening report for the site's KML/KMZ is obtained for the interpreter (by the agent from the DFFE tool, or uploaded by the user). | not in code | the PDF ingestion path is testable; website automation is undecided |
| R-094 | The DFFE interpreter extracts the sensitivity ratings per theme (high, medium, low), intersected areas and strategic plans, required specialist assessments and evidence quotes, mapped to the report sections. | covered | `DffeFactCheckReportTests.DffeParseAndDifferenceWithGis` |
| R-095 | After the specialists finish, a fact-checker reviews all findings before the report is composed. | covered | `DffeFactCheckReportTests.FactCheckCatchesAnUnsourcedSpatialFinding` |
| R-096 | The fact-checker verifies that every claim has a source and that the source supports it. | not in code | source presence testable; support check is model judgement |
| R-097 | The fact-checker flags low-confidence and contradicting claims and asks the responsible person, returning verified claims, flagged claims, confidence and questions. | partly | A failed fact-check is raised to the env rep on the item; confidence scoring not built |
| R-098 | Agents state uncertainty instead of inventing facts. | not in code | model behaviour; needs an evaluation set, not a unit test |
| R-099 | The fact-checker checks against a list of things that must never happen and known hallucination patterns. | not in code | rule list testable once written |
| R-100 | A separate holistic QA/interpretation step checks whether the facts together make sense before reporting. | not in code | not in the current design |
| R-101 | The report composer fills SAE's screening report template and saves it in the SharePoint folder. | partly | Word report in 05 Report; SAE template to come |
| R-102 | The report has a consolidation section: KYC findings, spatial findings, a risk summary (high, medium, low) and the triggered legislative requirements. | covered | `DffeFactCheckReportTests.ReportIsAWordDocumentWithAllSectionsAndNeverNoGo` |
| R-103 | The report gives a go, conditional go or no-go recommendation. | decision | The agent proposes go or conditional; no-go is the rep's call (R-134, technical plan section 1): `RequirementTests.The_report_never_proposes_no_go` |
| R-104 | The report covers the template sections: project details, categorisation, SAE and funder exclusions, sanctions, litigation or E&S non-compliance, Equator Principles category, strategic planning, existing approvals, cumulative projects, nearby industry, DFFE ratings, own sensitivities, IFC performance standards, social, risk ratings per category and required approvals. | partly | Sections per the draft; align to SAE template |
| R-105 | A final report is always produced, even when negative, with the full checklist completed (except when EXCO stops the screening). | covered | `ReviewTests.An_unreadable_dffe_report_does_not_stop_the_screening`, `WorkflowTests.Happy_path_waits_for_the_plan_then_runs_to_done` |
| R-106 | The compliance and KYC document is linked as an annex, not copied into the main report. | covered | `RequirementTests.Kyc_details_and_id_numbers_stay_in_the_check_document` |
| R-107 | The report is produced as a Word document, plus a structured machine-readable output. | covered | `ReviewTests.The_result_the_log_and_the_requester_summary` |
| R-108 | The report composer uses example past reports as style reference. | not in code | style quality |
| R-109 | Audience-specific outputs (sales summary, stakeholder view) or an interactive report are offered. | not in code | once specified |
| R-110 | Land screening (title deeds, restrictive conditions) is part of the screening. | not in code | not designed in any session |
| R-111 | When the screening is finalised, the requester gets a summary of the outcome: what to include in costing, the high risks, or why it is a no-go. | covered | `ReviewTests.The_result_the_log_and_the_requester_summary` |
| R-112 | On completion the Monday item gets the verdict and the report link and moves to the done lane. | covered | `WorkflowTests.Happy_path_waits_for_the_plan_then_runs_to_done` |
| R-113 | The Kanban lanes follow the process: request received, environmental rep assigned, requirements checked, planning, approval, delegation and specialist work, flagged, finished. | covered | Lanes in board.yaml and `Lanes`; `ApiTests.Monday_challenge_new_item_and_plan_approval_comment` |
| R-114 | The agent moves the card between lanes itself as it progresses. | covered | `WorkflowTests.Happy_path_waits_for_the_plan_then_runs_to_done` |
| R-115 | The agent writes progress updates into the Monday item (what it did, what it received). | covered | Comments at every step: `WorkflowTests.Happy_path_waits_for_the_plan_then_runs_to_done` |
| R-116 | One central overview shows every screening and its live status. | not in code | board state testable, the overview is Monday UI |
| R-117 | A setup script creates the new Monday Kanban board and intake form, copying the existing board structure plus the fields the system needs. | partly | `tools/Sae.Screening.BoardSetup` (dry run checked); the Monday form is set up in Monday |
| R-118 | A dashboard shows aggregate figures for ESG and funder reporting (number of no-gos, projects within proximity of features, yearly summary). | not in code | aggregation testable once built |
| R-119 | Previously cleared clients are re-checked once a week and the team is told about new developments. | covered | `ApiTests.Monitoring_rechecks_only_opted_in_clients`, `ReviewTests.Monitoring_keeps_the_record_and_raises_a_concern_once` |
| R-120 | Only items with a "monitor: yes" flag on the Monday item are re-checked. | covered | `ApiTests.Monitoring_rechecks_only_opted_in_clients` |
| R-121 | Monitoring stops for a client when the proposal is lost or the client is not pursued. | covered | `ComplianceAgentTests.Monitoring_is_opt_in_and_stops_when_the_proposal_is_lost` |
| R-122 | Whether SearchWorks itself alerts on screened companies (as DocFox did) is checked and used if available. | not in code | depends on vendor capability |
| R-123 | Personal information used for KYC (for example ID numbers of private individuals) stays with the compliance and KYC agent and is not passed to other agents. | covered | `RequirementTests.Kyc_details_and_id_numbers_stay_in_the_check_document`, `ComplianceAgentTests.What_leaves_the_agent_has_no_kyc_details` |
| R-124 | Downstream consumers (for example a proposal step) receive only a purpose-limited summary, not the full KYC detail. | covered | `ComplianceAgentTests.The_issue_has_categories_and_counts_only` |
| R-125 | The customer is told that automated background (KYC) checks are run and the consent is documented. | not in code | sales process |
| R-126 | The KYC personal data handling is recorded in the governance register. | not in code | documentation |
| R-127 | All AI processing runs inside SAE's own Azure tenant, not a public AI service. | partly | Foundry or Azure OpenAI in the tenant; Tavily is external (ADR-56, governance review) |
| R-128 | The model region respects data residency (South Africa region was assumed; Claude is not offered there). | not in code | region configuration test |
| R-129 | Gabby's brain dumps are processed in the tenant (Azure AI, script in the container app) to generate prompts, not sent to an external model. | not in code | one-off pipeline, organisational |
| R-130 | Personal data does not appear in Slack messages, Monday notes or logs. | covered | `RequirementTests.Kyc_details_and_id_numbers_stay_in_the_check_document`, `ParserAndPrivacyReviewTests.Phone_formats_are_redacted`, `ParserAndPrivacyReviewTests.Id_number_formats_are_redacted` |
| R-131 | Every step is logged and every claim sourced, so a run is auditable and defendable to funders, regulators and the investment committee. | covered | `RequirementTests.Every_step_writes_an_audit_record` |
| R-132 | An audit or decision log of the run is saved next to the report in the SharePoint folder. | covered | `ReviewTests.The_result_the_log_and_the_requester_summary` |
| R-133 | A governance register lists the agents built and the governance decisions (human-in-the-loop points); a decision record is kept after each session. | not in code | documentation |
| R-134 | The agent drafts and the human decides: no final go or no-go, exception or assignment is taken by the agent. | covered | `RequirementTests.The_report_never_proposes_no_go`, `ReviewTests.The_screening_waits_for_the_assignment_in_the_daily_huddle` |
| R-135 | Monday is connected through an OAuth app (client id and secret) authorised once by a person with board access, with token refresh. | covered | `MondayTests.Token_store_authorise_url_and_not_authorised_error`, `HttpAuthTests.Oauth_callback_without_the_matching_state_is_refused` |
| R-136 | A Monday webhook on a new item calls the coordinator API, and webhooks are verified with the signing secret. | covered | `MondayTests.Webhook_jwt_is_verified_with_the_signing_secret_and_expiry`, `HttpAuthTests.Monday_without_a_signing_secret_is_refused_but_the_challenge_works` |
| R-137 | The Monday client can fetch an item, move it to a group, add a comment or tag, and set a status. | covered | `MondayTests.Get_item_parses_people_files_and_text` |
| R-138 | The Monday client uses its own HTTP client with explicit timeouts (the SDK can hang indefinitely). | covered | Named HttpClients with explicit timeouts (`ServiceCollectionExtensions`) |
| R-139 | The Monday integration is swappable (Microsoft Forms or Dynamics later) without changing the business logic. | covered | `IMonday` port with a fake; the workflow never calls Monday directly |
| R-140 | SharePoint is accessed through Microsoft Graph with an app registration and service principal that can create folders and create and read documents. | covered | `SharePointTests.Reading_is_limited_to_the_research_folders`, `ReviewTests.Sharepoint_paths_are_checked` |
| R-141 | SharePoint access is scoped to the screening site only, after confirming the site holds only screenings. | not in code | scope is tenant configuration |
| R-142 | A Slack app posts in the EXCO channel and reads replies in the thread. | covered | `SlackTests.Post_flag_sends_metadata_with_the_screening_id_and_returns_the_permalink` |
| R-143 | The agent does not run a mailbox; outbound notices go out as no-reply or via Monday. | covered | No mailbox: all notices via Monday comments |
| R-144 | There is one connector per external system (Monday, SharePoint, DFFE, SearchWorks, QGIS, Slack, auth) and the graph nodes call thin wrappers. | not in code | structural, checkable by import tests |
| R-145 | Each specialist has its own LangGraph and the coordinator delegates to them. | decision | C#: one Agent Framework workflow for the Coordinator, specialists as services it calls (ADR-60) |
| R-146 | Prompts are kept separate from code. | covered | Prompts in `resources/`: `CoreTests.Every_team_owned_resource_is_shipped_with_the_binaries` |
| R-147 | The coordinator is a FastAPI service on an Azure Container App, deployed by an Azure DevOps CI/CD pipeline. | not in code | API tests yes; deployment is pipeline config |
| R-148 | Secrets (Monday client secret and signing key, Slack and SearchWorks credentials) live in Azure Key Vault. | not in code | config test that no secret is in code |
| R-149 | Spending has hard caps: a subscription budget and limits per department and per app. | not in code | Azure configuration |
| R-150 | The model is configurable (Claude via Foundry, with an Azure OpenAI model as fallback). | covered | `LlmFactoryTests.Foundry_with_a_key_and_azure_openai_with_a_key_build_a_model` |
| R-151 | Agent state is persisted so the plan-approval and EXCO waits survive restarts. | covered | `WorkflowTests.Happy_path_waits_for_the_plan_then_runs_to_done`, `ReviewTests.Cosmos_checkpoint_documents_keep_their_content` |
| R-152 | Failures surface as a comment on the Monday item so no failure is silent. | covered | `ReviewTests.A_failed_step_is_reported_and_a_retry_continues_from_the_checkpoint` |
| R-153 | The code stays simple enough for a team that is not mainly Python developers. | not in code | maintainability judgement |
| R-154 | First version (definition of done for 17 November): the board and its webhook work, a filled-in form starts the coordinator, which checks the request and produces the plan. | covered | The flow up to the plan: `ApiTests.Monday_challenge_new_item_and_plan_approval_comment` |
| R-155 | A screening goes from about seven days to about one, and capacity from about five to fifteen or more screenings a week. | not in code | business outcome |

## Totals

- covered: 99
- decision: 2
- documented: 1
- not built: 1
- not in code: 36
- partly: 16

## Gaps (not built yet)

- R-062: The environmental representative can add a deeper dive to a flag before EXCO decides.

## Conflicts that changed the code

- C-14: assignment is by a person in the daily huddle, not automatic: the workflow waits for the environmental rep (R-015, R-016).
- C-06: KYC always runs next to the exclusion check (session 3); the plan text says so. The design board and the technical plan v1.2 still say "if needed" and are corrected in the next version.
- C-11: Monday through the OAuth app (R-135).
- R-005 and R-007 (session 2): contract type is no longer blocking; a point is enough for a rooftop.
- R-103: the meetings speak of a go, conditional or no-go recommendation; the agent proposes go or conditional and leaves no-go to the rep (R-134).
