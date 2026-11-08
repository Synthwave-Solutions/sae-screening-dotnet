"""Create the new screening board in Monday from config/board.yaml (feature F3).

    uv run python -m scripts.setup_monday_board --dry-run     # print what it would create
    MONDAY_API_KEY=... uv run python -m scripts.setup_monday_board

Run with the service-account key from Key Vault. First run on a test workspace: the status-label
payload of create_column differs between Monday API versions, so check the Stage column after the run.
"""
import argparse
import json
import sys
from pathlib import Path

import yaml

ROOT = Path(__file__).resolve().parents[1]


def plan(cfg: dict) -> list[tuple[str, dict]]:
    steps = [("create_board", {"board_name": cfg["board_name"], "board_kind": cfg["board_kind"]})]
    stage = cfg["stage_column"]
    labels = {str(i): name for i, name in enumerate(stage["lanes"])}
    steps.append(("create_column", {"id": stage["id"], "title": stage["title"], "column_type": "status",
                                    "defaults": json.dumps({"labels": labels})}))
    for col in cfg["columns"]:
        args = {"id": col["id"], "title": col["title"], "column_type": col["type"]}
        if col.get("labels"):
            args["defaults"] = json.dumps({"settings": {"labels": [{"id": i + 1, "name": n} for i, n in enumerate(col["labels"])]}})
        steps.append(("create_column", args))
    return steps


def run(cfg: dict) -> str:
    from connectors.monday import gql

    board_id = gql(
        "mutation ($name: String!, $kind: BoardKind!) { create_board(board_name: $name, board_kind: $kind) { id } }",
        {"name": cfg["board_name"], "kind": cfg["board_kind"]},
    )["create_board"]["id"]
    print(f"board {board_id} created")
    for op, args in plan(cfg)[1:]:
        q = ("mutation ($board: ID!, $id: String, $title: String!, $type: ColumnType!, $defaults: JSON) "
             "{ create_column(board_id: $board, id: $id, title: $title, column_type: $type, defaults: $defaults) { id } }")
        out = gql(q, {"board": board_id, "id": args["id"], "title": args["title"],
                      "type": args["column_type"], "defaults": args.get("defaults")})
        print(f"  column {out['create_column']['id']}: {args['title']}")
    return board_id


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--config", default=str(ROOT / "config" / "board.yaml"))
    ap.add_argument("--dry-run", action="store_true")
    a = ap.parse_args(argv)
    cfg = yaml.safe_load(Path(a.config).read_text())
    if a.dry_run:
        for op, args in plan(cfg):
            print(op, args)
        return 0
    print(f"MONDAY_BOARD_ID={run(cfg)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
