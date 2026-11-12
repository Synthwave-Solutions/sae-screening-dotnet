# Operations: running and supporting the screening agent (Python reference)

The C# main branch is what SAE runs (ADR-59). This page describes the same behaviour for the Python reference.

## Where things are

| What | Where |
|---|---|
| The screening status per Monday item | `GET /screenings/{item_id}` (jobs token): what it waits for, the next step, the last error, the events |
| Graph checkpoints | Postgres (`CHECKPOINT_POSTGRES_URL`), or in memory locally; thread id = Monday item id |
| Per step audit records | the audit sink: one record per step with screening, step, status, time and latency |
| Documents | the screening's SharePoint folder: 01 Request, 02 Spatial, 03 DFFE, 04 Compliance, 05 Report |
| The conversation with people | the Monday item (comments, lane) and, for compliance flags, the thread in the EXCO Slack channel |

Every comment the agent writes starts with `[Screening agent]`. The webhook and the reply parsers ignore those
comments, so the agent never answers itself.

## A screening waits

| Waiting for | Who answers | How |
|---|---|---|
| `missing_info` | sales (company and KYC fields) or engineering (the rest); the env rep is informed | update the item, then comment "updated" |
| `assignment` | the daily huddle | put the environmental rep on the item (column `env_rep`); the change starts the folder and the plan |
| `plan_approval` | the environmental rep only | comment "approved", or what to change |
| `xco_decision` | EXCO in Slack, or on the item Rethabile and `MONDAY_EXCO_APPROVER_IDS` | reply in the Slack thread (see `exco-guide.md`), or comment on the item |

A comment that does not answer what the screening waits for, or comes from someone who may not answer it, is
ignored: nothing breaks. Replies are read with negations in mind: "not approved" and "do not proceed" are a no.

## Common situations

| Situation | Check | Action |
|---|---|---|
| A new item did not start a screening | Monday webhook on the board, `/health`, logs for `/webhooks/monday` | Re-add the webhook; a new comment does not start a screening, a new item does |
| The Monday webhook returns 401 | `MONDAY_SIGNING_SECRET` | Outside fake mode the webhook fails closed without the signing secret |
| EXCO answered but nothing happened | Was it in the thread under the agent's message? Is the author in `EXCO_APPROVER_SLACK_IDS`? | Answer in the thread; the 10-minute polling job picks it up |
| The status shows an error | The comment on the item, `error` in `/screenings/{item_id}`, the logs | Fix the cause (for example a missing secret), then `POST /jobs/retry/{item_id}`: the failed step runs again from the checkpoint, nothing before it is repeated |
| A request waits for the environmental rep | The item says it starts when a rep is assigned | Put the rep on the item in the daily huddle |
| The spatial model or the DFFE report fails | The finding in the report says so | Nothing stops: a person screens the layers or reads the DFFE report |
| Slack is down | The agent posts the flag on the Monday item instead | EXCO can decide with a comment on the item |
| Monday says "not authorised" | The OAuth token is missing or expired without a refresh token | A person with board access opens `/oauth/monday/start` again (the callback checks the state cookie) |

## Secrets

Secrets live in Key Vault and are read with the managed identity. Changing a secret is an IT action with approval;
the agent never changes credentials itself.

## Scheduled jobs

All need `Authorization: Bearer <JOBS_TOKEN>` (compared in constant time).

| Job | Schedule | Endpoint |
|---|---|---|
| EXCO polling fallback (one broken thread never stops the others; reported as `failed`) | every 10 minutes | `POST /jobs/exco-poll` |
| Client monitoring (dated document, SearchWorks asked again, active screenings skipped, the same issue not raised twice) | weekly | `POST /jobs/monitoring` |
| Reminders for waiting screenings (`STALE_AFTER_DAYS`) and due dates (`DUE_SOON_DAYS`) | daily | `POST /jobs/stale` |
| Retry after a failure | by hand | `POST /jobs/retry/{item_id}` |

Run a single replica: the per-screening lock, the last error and the last monitoring issue are in process.
