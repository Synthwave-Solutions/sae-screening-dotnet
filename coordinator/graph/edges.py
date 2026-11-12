"""Conditional edges: qualify, the plan gate, the compliance gate and the XCO decision."""


def after_intake(state: dict) -> str:
    return "request_info" if state.get("missing") else "assign"


def after_assign(state: dict) -> str:
    return "provision" if state.get("env_rep") else "request_assignment"


def after_plan_approval(state: dict) -> str:
    return "compliance_first" if state.get("plan_approved") else "plan"


def after_compliance(state: dict) -> str:
    return "xco_decision" if state["compliance"]["status"] == "flag" else "delegate"


def after_record(state: dict) -> str:
    return "delegate" if state.get("xco_decision") == "exception" else "close_not_compliant"
