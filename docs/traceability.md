# Traceability: requirements to the Python tests

The full matrix (155 requirements from the meetings, 18 conflicts, the status of each) lives on the C# main branch
in `docs/traceability.md`: main is the version SAE maintains (ADR-59). This page lists the requirements and review
findings that the Python reference also proves, with the Python test. A requirement not listed here is either the
same design without a Python test, or **C# only** (see the end). The catalogue itself: [`requirements.md`](requirements.md).

| ID | Requirement (short) | Python test |
|---|---|---|
| R-005 | A missing contract type or description does not block; a missing footprint, property or infrastructure does | `test_quality.test_contract_type_and_description_do_not_block` |
| R-007 | A point is fine for a rooftop; a ground mount needs a valid polygon | `test_quality.test_a_point_is_fine_for_a_rooftop`, `test_quality.test_an_invalid_polygon_is_missing_information` |
| R-008, R-009 | Missing company and KYC data from sales, the rest from engineering; the env rep informed | `test_graph.test_missing_information_asks_reps_and_waits` |
| R-010 | A screening that waits too long or nears its due date is raised | `test_quality.test_stale_job_raises_a_screening_whose_due_date_is_close` |
| R-011 | Rooftop skips DFFE | `test_graph.test_rooftop_skips_dffe` |
| R-015, R-016 | The env rep is assigned by a person; the assignment starts the folder and the plan (ADR-65) | `test_quality.test_screening_waits_for_the_env_rep_and_the_column_change_resumes_it` |
| R-078 | A spatial or DFFE error is a finding, never a stop | `test_quality.test_a_spatial_error_is_a_finding_not_a_stop` |
| R-111, R-112 | The env rep and the requester get the summary; the card moves to Done | `test_quality.test_result_and_log_land_in_the_report_folder_and_the_requester_is_told`, `test_graph.test_happy_path_waits_for_plan_then_runs_to_done` |
| R-132 | The result and the log sit in 05 Report | `test_quality.test_result_and_log_land_in_the_report_folder_and_the_requester_is_told` |
| R-152 | A failure is a comment on the item; a retry continues from the checkpoint | `test_quality.test_a_failure_is_commented_and_the_retry_continues_from_the_checkpoint` |
| ADR-64 | A sanctions hit without a registration number fails closed | `test_compliance.test_a_sanctions_hit_without_a_registration_number_fails_closed` |
| ADR-66 | Only the env rep approves the plan; only the named approvers decide a flag on the item; the agent never answers itself | `test_quality.test_only_the_env_rep_approves_the_plan`, `test_quality.test_xco_decision_is_limited_to_the_named_approvers`, `test_quality.test_webhook_ignores_the_agents_own_comment` |
| Review | Replies read negations | `test_quality.test_plan_reply_reads_negations`, `test_quality.test_exco_reply_reads_negations` |
| Review | Webhook fails closed, OAuth state cookie, jobs token on the status endpoint | `test_quality.test_monday_webhook_fails_closed_without_a_signing_secret`, `test_quality.test_oauth_callback_checks_the_state_cookie`, `test_quality.test_screening_state_needs_the_jobs_token` |
| Review | Issue line has categories and counts only; registration numbers by number groups; research never matched; "no record" per line; unmatched names reach the client | `test_quality.test_issue_line_has_categories_and_counts_only`, `test_quality.test_registration_numbers_compare_by_number_groups`, `test_quality.test_research_text_is_never_matched_against_the_exclusion_list`, `test_quality.test_no_record_clears_its_own_line_not_the_page`, `test_quality.test_unmatched_report_names_still_reach_the_client` |
| Review | Monitoring: dated document, fresh SearchWorks, active screenings skipped, no repeated issue | `test_quality.test_monitoring_skips_active_screenings_and_does_not_repeat_an_issue` |
| Review | POPIA formats (SA ID with Luhn, phone numbers, e-mail) | `test_quality.test_personal_data_in_common_formats_is_redacted`, `test_quality.test_an_id_number_must_pass_the_luhn_check` |
| Review | Safe SharePoint names and paths | `test_quality.test_names_and_paths_are_safe` |
| Review | One broken EXCO thread never stops the poll | `test_quality.test_one_broken_thread_does_not_stop_the_poll` |

## C# only

- Resume after a process restart from durable checkpoints (Cosmos DB in C#; the Python reference uses Postgres
  when configured, but there is no test for it).
- The checkpoint privacy test (no KYC details in the stored checkpoint files).
- KMZ and shapefile intake, and the Monday GraphQL, SharePoint, Slack and SearchWorks HTTP clients against a fake
  HTTP handler.
- The binaries shipping every team-owned resource file.

## Gaps (not built in either branch)

- R-062: the environmental representative can add a deeper dive to a flag before EXCO decides.
