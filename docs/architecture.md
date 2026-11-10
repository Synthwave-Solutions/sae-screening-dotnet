# Architecture

```
Monday board ──webhook──▶ Coordinator (Container App, external) ◀──events── Slack (EXCO channel)
     ▲                        │  LangGraph state machine, checkpointed per screening
     │ comments, tags, lanes  │  Claude through Microsoft Foundry, in Solar Africa's tenant (managed identity)
     │                        │  /jobs/exco-poll (every 10 min), /jobs/monitoring (scheduled)
     │                        ▼
     └──────────────── Connectors (Container App, internal)
                              ├─ Monday GraphQL   (API key in Key Vault, board-scoped)
                              ├─ SharePoint Graph (service principal, Sites.Selected)
                              ├─ Slack Web API    (the agent's own app, EXCO channel)
                              ├─ SearchWorks      (report PDF in 04 Compliance now, API after sign-off)
                              ├─ DFFE report      (PDF in the folder, ground mount only)
                              └─ PyQGIS runner    (standard spatial model)
```

## The Coordinator graph

```
START → intake_check ─missing─▶ request_info → await_info ⏸ ─┐
              │ complete                                     │
              ▼                                              │
           assign → provision → plan → request_approval → plan_approval ⏸
              ▲                   ▲                             │
              └───────────────────┴──── changes requested ──────┤ approved
                                                                ▼
                                   compliance_first ─flag─▶ xco_decision ⏸ → record_decision
                                          │ clear                               │exception   │not compliant
                                          ▼                                     ▼            ▼
                                       delegate ◀───────────────────────────────┘   close_not_compliant → END
                                          ▼
                                       compose → deliver → END
```

⏸ = a LangGraph `interrupt`. The graph is checkpointed and waits for a person:

| Waits for | Who answers | What resumes it |
|---|---|---|
| missing_info | sales or engineering rep | a Monday comment "updated" (fields are re-read from the item) |
| plan_approval | environmental rep | a Monday comment "approved" / "go ahead"; anything else is feedback for a new plan version |
| xco_decision | EXCO | a reply or a thumbs up in the EXCO Slack thread, or a Monday comment. Any sign of an okay is an exception; "not compliant" closes (ADR-35) |

Side effects (comments, uploads, Slack posts) sit in the node before each wait, because LangGraph re-runs an
interrupted node from the top when it resumes. The decision itself is logged by `record_decision`.

## Compliance & KYC

See [`compliance-kyc.md`](compliance-kyc.md). Two separate checks, a separate check document in 04 Compliance,
and on a flag the EXCO channel in Slack. KYC details never enter the graph state (ADR-41): the state carries
the verdict, the counts and the document link.

## Data and privacy

- Everything runs in Solar Africa's Azure tenant; the model is Claude through Microsoft Foundry (ADR-42).
- Personal information (for example an ID number of a private individual) lives only in the check document in
  SharePoint. Monday notes, Slack messages and logs go through `privacy.redact` (ADR-40).
- Secrets live in Key Vault; the apps read them with the managed identity.

## Audit

Every node writes one record: thread_id (the Monday item id), node, input, output, status, timestamp,
latency. Stdout JSON (picked up by Log Analytics), plus the `audit_log` table when Postgres is on.
