"""Delegate to the specialists. DFFE only for ground mount. Stubs until each specialist is designed."""
from coordinator.graph import lanes
from coordinator.graph.deps import Deps


def delegate(state: dict, deps: Deps) -> dict:
    deps.connectors.move_to_lane(state["screening_id"], lanes.SCREENING)
    results = {"spatial": deps.specialists["spatial"](state)}
    if state["fields"].get("screening_type") == "ground_mount":
        results["dffe_interpreter"] = deps.specialists["dffe_interpreter"](state)
    return {"specialist_results": results, "events": [f"delegate: {', '.join(results)}"]}
