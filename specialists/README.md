# Specialists

Each specialist is its own package with its own system instructions (ADR-11). The Coordinator calls them
from the `delegate` node; until a specialist is designed it returns a stub so the graph runs end to end.

| Specialist | Status | Session | Notes |
|---|---|---|---|
| compliance | rules drafted, deterministic agent + tests | 3 (10 Nov) | Runs first, hard stop on a flag (ADR-03, ADR-04) |
| spatial | catalogue drafted (14 layers named by Gabby), reference runner + tests | 3 (10 Nov) | Catalogue is the system instruction (ADR-10) |
| dffe_interpreter | stub | 4 (17 Nov) | Ground mount only; notes differences with the spatial buffers |
| intake_triage | stub (Coordinator does the completeness check) | later | Point instead of polygon goes back to the rep |
| factcheck | stub | 5 | Every finding sourced |
| report | stub | 5 | Report in the team template, consolidation section, outcome summary |

Instructions are drafted from the in-tenant brain dump run (ADR-21) and approved by the owner before going live:
Gabby for the screening method, Rethabile for compliance and exclusions.
