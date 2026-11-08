# Architecture

```
Monday board ──webhook──▶ Coordinator (Container App, external)
     ▲                        │  LangGraph state machine, checkpointed per screening
     │ comments, tags, lanes  │  Claude via Azure AI Foundry (managed identity)
     │                        ▼
     └──────────────── Connectors (Container App, internal)
                              ├─ Monday GraphQL   (API key in Key Vault, board-scoped)
                              ├─ SharePoint Graph (service principal, Sites.Selected)
                              ├─ KYC tool         (SearchWorks report, API later)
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
                                            compliance_first ─flag─▶ xco_decision ⏸
                                                  │ clear              │exception  │not compliant
                                                  ▼                    ▼           ▼
                                               delegate ◀──────────────┘   close_not_compliant → END
                                                  ▼
                                               compose → deliver → END
```

⏸ = a LangGraph `interrupt`. The graph is checkpointed and waits for a Monday comment:

| Waits for | Who answers | Comment that resumes it |
|---|---|---|
| missing_info | sales or engineering rep | "updated" (fields are re-read from the item) |
| plan_approval | environmental rep | "approved" / "go ahead", anything else is feedback for a new plan version |
| xco_decision | XCO through Rethabile | "XCO: exception" or "XCO: not compliant" |

Side effects (comments, uploads) sit in the node before each wait, because LangGraph re-runs an
interrupted node from the top when it resumes.

## Audit

Every node writes one record: thread_id (the Monday item id), node, input, output, status, timestamp,
latency. Stdout JSON now (picked up by Log Analytics); an Azure SQL table when the checkpointer moves there.
