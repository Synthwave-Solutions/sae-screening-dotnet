# Spatial Analysis agent

> Ported to C#: the logic lives in `src/Sae.Screening.Spatial` (NetTopologySuite instead of QGIS, ADR-61), the catalogue in `resources/spatial`. File names below refer to the Python reference where they differ.

Designed in working session 3 (10 November 2026). Decisions: ADR-49 to ADR-53 in [`adr/README.md`](adr/README.md).

## What it does

Runs after Compliance is clear, in parallel with the DFFE Interpreter. It takes the site polygon (KML or
shapefile from the request) and runs the standard model, layer by layer, the way the team does it in QGIS:

1. **Which layers:** the national layers, plus the province files of the province the site is in.
2. **Overlap:** does the site intersect a feature of the layer?
3. **Proximity:** does the site's buffer reach a feature? The agent draws the buffer itself; the distance comes
   from the catalogue (session 3 examples: rivers 100 m, wetlands 500 m, other renewable projects 30 km).
4. **Attributes:** per hit, read the attribute that matters (which biodiversity area: CBA, ESA, degraded;
   which river, how modified). The catalogue's attribute rules set the risk.
5. **Findings document:** a checklist of yes or no per layer with the attribute and the risk, the focus for an
   on-site investigation, and what it triggers in Appendix B.

A spatial finding never stops the screening (ADR-48). A desktop hit can be wrong (a dam classified as a
wetland), so a high-risk item becomes the focus of an on-site investigation and, where needed, a fatal flaw
assessment (ADR-50). The report is always produced.

## Files

| File | Role |
|---|---|
| `specialists/spatial/layer_catalogue.yaml` | Per layer: file, scope and province, buffer, attribute, attribute rules, rule, meaning, legislation, checklist item, triggers |
| `specialists/spatial/triggers.yaml` | Appendix B trigger list (environmental authorisations, permits) |
| `specialists/spatial/runner.py` | The model: province, overlap, buffer, attributes, risk |
| `specialists/spatial/qgis_runner.py` | Reads and reprojects the layers with QGIS, same evaluation |
| `specialists/spatial/document.py` | The spatial findings document in 02 Spatial |
| `specialists/spatial/instructions.md` | System instructions |

## From Gabby

- A table: layer, buffer, the attribute that matters, and the rule per attribute value. Plus a recording.
- The Appendix B trigger list per layer.
- Where the layers live: SharePoint (spatial data used to screen), mirrored to Azure Files (`LAYERS_LOCAL_PATH`).

## Later (nice to have)

Imagery checks (is it really a wetland; is the building older than 60 years for heritage), a settings screen
for the catalogue, and Gabby's QGIS model export as a cross-check.
