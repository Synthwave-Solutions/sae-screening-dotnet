"""Provision the SharePoint workspace: folder named site name plus site ID, linked on the item (US-5, US-9)."""
from coordinator.graph import lanes
from coordinator.graph.deps import Deps


def provision(state: dict, deps: Deps) -> dict:
    f = state["fields"]
    path, url = deps.connectors.create_screening_folder(f["site_name"], f["site_id"])
    deps.connectors.set_link(state["screening_id"], "screening_folder", url, "Screening folder")
    deps.connectors.move_to_lane(state["screening_id"], lanes.PLAN_APPROVAL)
    return {"folder_path": path, "folder_url": url, "events": ["provision: folder created"]}
