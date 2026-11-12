# Operations: running and supporting the screening agent

## Where things are

| What | Where |
|---|---|
| The screening status per Monday item | `GET /screenings/{itemId}`: what it waits for, finished, outcome, last error |
| Workflow checkpoints | Cosmos DB container `checkpoints` (partition `/sessionId` = Monday item id), or `Screening:CheckpointPath` locally |
| Per step audit records | the container logs (Log Analytics): one JSON line per step with screening, step, status, time and latency |
| Documents | the screening's SharePoint folder: 01 Request, 02 Spatial, 03 DFFE, 04 Compliance, 05 Report |
| The conversation with people | the Monday item (comments, lane) and, for compliance flags, the thread in the EXCO Slack channel |

## A screening waits

| Waiting for | Who answers | How |
|---|---|---|
| `missing_info` | sales or engineering rep | update the item, then comment "updated" |
| `plan_approval` | environmental rep | comment "approved", or what to change |
| `xco_decision` | EXCO | reply in the Slack thread (see `exco-guide.md`), or comment on the item |

A comment that does not answer what the screening waits for is ignored: nothing breaks.

## Common situations

| Situation | Check | Action |
|---|---|---|
| A new item did not start a screening | Monday webhook on the board, `/health`, logs for `/webhooks/monday` | Re-add the webhook; a new comment does not start a screening, a new item does |
| EXCO answered but nothing happened | Was it in the thread under the agent's message? Is the author in `Screening:ExcoApproverSlackIds`? | Answer in the thread; the 10-minute polling job picks it up |
| The status shows an error | The comment on the item, `Error` in `/screenings/{itemId}`, the logs | Fix the cause (for example a missing secret), then `POST /jobs/retry/{itemId}`: the failed step runs again, nothing before it is repeated |
| A request waits for the environmental rep | The item says it starts when a rep is assigned | Put the rep on the item in the daily huddle; the change starts the screening |
| Slack is down | The agent posts the flag on the Monday item instead | EXCO can decide with a comment on the item |
| Annexure A could not be read | The check document says the built-in fallback list was used | Check `Screening:AnnexureAPath` and the file in SharePoint |
| Monday says "not authorised" | The OAuth token is missing or expired without a refresh token | A person with board access opens `/oauth/monday/start` again |

## Secrets

Secrets live in Key Vault and are read with the managed identity. Changing a secret is an IT action with approval;
the agent never changes credentials itself.

## Scheduled jobs

| Job | Schedule | Endpoint |
|---|---|---|
| EXCO polling fallback | every 10 minutes | `POST /jobs/exco-poll` |
| Client monitoring | weekly | `POST /jobs/monitoring` |
| Reminders for waiting screenings and due dates | daily | `POST /jobs/stale` |
| Retry after a failure | by hand | `POST /jobs/retry/{itemId}` |

`GET /screenings/{itemId}` also needs the jobs token. Run a single replica: the per-screening lock is in process.

Both need `Authorization: Bearer <jobs-token>`.
