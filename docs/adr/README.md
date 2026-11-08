# Architecture decision records

The decision log from working session 2 (3 November 2026), as shared in the technical plan v1.0 Appendix A.
New decisions from later sessions are appended here with the next number. Status: accepted unless marked open.

| ADR | Decision | Status | Consequence |
|

## Proposed in session 3 (10 November 2026), to confirm in the room

| ADR | Decision | Status | Consequence |
|---|---|---|---|
| ADR-22 | The layer catalogue is the Spatial agent's system instruction | proposed | The agent applies buffers and rules from the catalogue, never chooses them; Gabby owns the catalogue |
| ADR-23 | A KYC name match without a matching registration number is a note | proposed | Fewer false hard stops; XCO only sees confirmed hits |
| ADR-24 | Acceptance by parallel run on the past screening | proposed | The agent must find every hit the team's own screening found before it touches a live screening |
| ADR-25 | One repository, one image, two container apps | proposed | Coordinator with external ingress for the webhook; connectors internal only |
