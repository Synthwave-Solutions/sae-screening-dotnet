"""Production runner: the same catalogue through PyQGIS, in the connectors service container.

Planned processing chain per layer (QGIS processing algorithms):
  native:reprojectlayer  -> one metric CRS
  native:buffer          -> site buffer at catalogue buffer_m
  native:extractbylocation (site, then buffer) -> hits
  attribute read         -> catalogue attribute field
  map export             -> layout at site extent and at buffer extent, team symbology

Built in the week of 17 November, once Gabby has confirmed the catalogue.
Acceptance: identical findings to runner.run_model, and every hit from the past screening found.
"""


def run_model_qgis(*args, **kwargs):
    raise NotImplementedError("PyQGIS runner is built after the layer catalogue is confirmed")
