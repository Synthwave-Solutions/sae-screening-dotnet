"""ScreeningState: the one typed object that travels through the graph and is checkpointed per screening."""
from operator import add
from typing import Annotated, Literal, TypedDict

ScreeningType = Literal["rooftop", "ground_mount"]


class ComplianceResult(TypedDict, total=False):
    status: Literal["clear", "flag"]
    findings: list[dict]
    list_versions: dict[str, str]


class ScreeningState(TypedDict, total=False):
    # identity
    screening_id: str  # the Monday item id, also the LangGraph thread_id
    board_id: str
    fields: dict  # the request form, as read from the Monday item

    # intake
    missing: list[str]
    site_geojson: dict  # WGS84 site polygon from the request file
    site_area_ha: float
    site_crs: str  # metric CRS used for buffers and areas
    env_rep: str  # Monday user id of the environmental rep assigned in the daily huddle

    # workspace
    folder_path: str  # for Graph calls
    folder_url: str  # for people, linked on the item

    # plan and approval (HITL gate 1)
    plan_doc_url: str
    plan_revision: int
    plan_approved: bool
    plan_feedback: str

    # compliance first (HITL gate 2)
    compliance: ComplianceResult
    xco_decision: Literal["exception", "not_compliant"]

    # specialists and report
    specialist_results: dict
    report_url: str
    outcome: Literal["go", "conditional", "no_go", "not_compliant"]  # a proposal; the rep decides
    outcome_reasons: list[str]

    # bookkeeping: appended by every node, never overwritten
    events: Annotated[list[str], add]
