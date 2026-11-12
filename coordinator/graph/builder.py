"""StateGraph wiring, checkpointer and interrupts for the Screening Coordinator."""
from functools import partial

from langgraph.checkpoint.memory import InMemorySaver
from langgraph.graph import END, START, StateGraph

from coordinator.audit import audited
from coordinator.graph import edges
from coordinator.graph.deps import Deps
from coordinator.graph.nodes.assign import assign, await_assignment, request_assignment
from coordinator.graph.nodes.compliance_first import (
    close_not_compliant,
    compliance_first,
    record_decision,
    xco_decision,
)
from coordinator.graph.nodes.compose import compose
from coordinator.graph.nodes.delegate import delegate
from coordinator.graph.nodes.deliver import deliver
from coordinator.graph.nodes.intake_check import intake_check
from coordinator.graph.nodes.plan import plan
from coordinator.graph.nodes.plan_approval import plan_approval, request_approval
from coordinator.graph.nodes.qualify import await_info, request_info
from coordinator.graph.state import ScreeningState


def _nodes() -> dict:
    from coordinator.graph.nodes.provision import provision

    return {
        "intake_check": intake_check,
        "request_info": request_info,
        "await_info": await_info,
        "assign": assign,
        "request_assignment": request_assignment,
        "await_assignment": await_assignment,
        "provision": provision,
        "plan": plan,
        "request_approval": request_approval,
        "plan_approval": plan_approval,
        "compliance_first": compliance_first,
        "xco_decision": xco_decision,
        "record_decision": record_decision,
        "close_not_compliant": close_not_compliant,
        "delegate": delegate,
        "compose": compose,
        "deliver": deliver,
    }


def make_checkpointer(postgres_url: str = ""):
    """In memory for local runs and tests; Postgres in Azure so a screening survives restarts and the
    days it can sit waiting for a plan approval or an XCO decision."""
    if not postgres_url:
        return InMemorySaver()
    from langgraph.checkpoint.postgres import PostgresSaver  # extra: sae-screening[postgres]
    from psycopg_pool import ConnectionPool

    pool = ConnectionPool(postgres_url, kwargs={"autocommit": True, "prepare_threshold": 0}, open=True)
    saver = PostgresSaver(pool)
    saver.setup()
    return saver


def build_graph(deps: Deps, checkpointer=None):
    g = StateGraph(ScreeningState)
    for name, fn in _nodes().items():
        g.add_node(name, audited(name, deps.audit)(partial(fn, deps=deps)))

    g.add_edge(START, "intake_check")
    g.add_conditional_edges("intake_check", edges.after_intake, ["request_info", "assign"])
    g.add_edge("request_info", "await_info")
    g.add_edge("await_info", "intake_check")
    g.add_conditional_edges("assign", edges.after_assign, ["provision", "request_assignment"])
    g.add_edge("request_assignment", "await_assignment")
    g.add_edge("await_assignment", "assign")
    g.add_edge("provision", "plan")
    g.add_edge("plan", "request_approval")
    g.add_edge("request_approval", "plan_approval")
    g.add_conditional_edges("plan_approval", edges.after_plan_approval, ["compliance_first", "plan"])
    g.add_conditional_edges("compliance_first", edges.after_compliance, ["xco_decision", "delegate"])
    g.add_edge("xco_decision", "record_decision")
    g.add_conditional_edges("record_decision", edges.after_record, ["delegate", "close_not_compliant"])
    g.add_edge("close_not_compliant", END)
    g.add_edge("delegate", "compose")
    g.add_edge("compose", "deliver")
    g.add_edge("deliver", END)
    return g.compile(checkpointer=checkpointer or make_checkpointer(deps.settings.checkpoint_postgres_url))
