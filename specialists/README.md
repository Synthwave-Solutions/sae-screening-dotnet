# Specialists

Each specialist is its own package with its own system instructions (ADR-11). The Coordinator calls them
from the `delegate` node; until a specialist is designed it returns a stub so the graph runs end to end.

| Specialist | Status | Session | Notes |
|---|---|---|---|
| compliance | designed in session 3: Annexure A, SearchWorks, online research, check document, EXCO in Slack, monitoring, tests | 3 (10 Nov) | Runs first; a flag goes to EXCO (ADR-26 to ADR-43, docs/compliance-kyc.md) |
| spatial | catalogue drafted (14 layers named by Gabby), reference runner and PyQGIS runner, tests | 3 (10 Nov) | Catalogue is the system instruction (ADR-10) |
| intake_triage | requirements per type drafted, instructions, KML parsing and polygon checks, tests | later | A point goes back to the rep |
| dffe_interpreter | PDF parser draft, GIS versus DFFE differences, tests | 4 (17 Nov) | Ground mount only |
| factcheck | source check on every finding, tests | 5 | Blocks unsourced findings |
| report | Word report with consolidation section and proposed outcome, tests | 5 | Align to the locked template |

Instructions are drafted from the in-tenant brain dump run (ADR-21) and approved by the owner before going live:
Gabby for the screening method, Rethabile for compliance and exclusions.
