# For EXCO: deciding on a compliance flag in Slack

When the screening agent finds a compliance or KYC issue, it stops the screening and asks EXCO to decide.
This page explains how (ADR-33, ADR-35, ADR-54).

## What you receive

A message from the Screening Agent in the EXCO Slack channel:

- the client and the site,
- the contract type (PPA or outright purchase),
- a short description of the project,
- the issue,
- the Compliance and KYC check document (attached, and linked).

## How to decide

Reply **in the thread under the agent's message**. The agent reads only that thread.

| You want to | Reply in the thread with, for example |
|---|---|
| Continue as an exception | "Okay, go ahead", "Approved", "Happy to proceed on these grounds: ...", or a thumbs up on the agent's message |
| Stop: not compliant | "Not compliant", "No, the issue stands", "Do not proceed" |
| Ask a question or discuss first | Anything else, for example a question. The agent keeps waiting |

- Any clear okay is enough. Grounds are welcome and are logged when you give them.
- The decision may take days, for example after a meeting. Nothing is lost while the agent waits.
- Discuss wherever you like, but post the final decision in the thread.

## What happens next

- **Exception:** the decision, who gave it, when and the grounds are recorded on the Monday item and in the check
  document, and the screening continues.
- **Not compliant:** the item moves to Finished (not compliant) on the Monday board.

## Common mistakes

| Mistake | Effect | Fix |
|---|---|---|
| Answering as a new message in the channel, not in the thread | The agent does not see it | Repeat the answer in the thread |
| Answering in a direct message to someone | The agent does not see it | Post it in the thread |
| Only a question mark or a remark | Not a decision; the agent keeps waiting | Reply with okay or not compliant |

The agent also checks the thread every 10 minutes, so a missed notification is picked up.
If someone outside the agreed approvers replies, the agent ignores it (configured by IT).
