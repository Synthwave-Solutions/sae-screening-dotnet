"""Provision the SharePoint workspace: folder named site name plus site ID, linked on the item (US-5, US-9).
The request's spatial file is copied into 01 Request, so the whole screening lives in one place."""
from connectors.paths import safe_name
from coordinator.graph import lanes
from coordinator.graph.deps import Deps


def provision(state: dict, deps: Deps) -> dict:
    f = state["fields"]
    path, url = deps.connectors.create_screening_folder(f["site_name"], f["site_id"])
    site_file = deps.connectors.get_item_file(state["screening_id"], "spatial_data")
    if site_file:
        deps.connectors.upload_file(f"{path}/01 Request", safe_name(site_file[0]), site_file[1])
    deps.connectors.set_link(state["screening_id"], "screening_folder", url, "Screening folder")
    deps.connectors.move_to_lane(state["screening_id"], lanes.PLAN_APPROVAL)
    deps.connectors.comment(state["screening_id"], f"Screening started. The folder is ready: {url}. The plan follows shortly.",
                            mention_user_ids=[r for r in (state.get("env_rep"),) if r])  # R-023
    return {"folder_path": path, "folder_url": url, "events": ["provision: folder created"]}
