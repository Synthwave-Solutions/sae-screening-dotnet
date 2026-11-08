.PHONY: install test lint run-coordinator run-connectors demo board-dry-run

install:
	uv sync --all-groups

test:
	uv run pytest -q

lint:
	uv run ruff check .

run-coordinator:
	uv run uvicorn coordinator.app:app --reload --port 8000

run-connectors:
	uv run uvicorn connectors.app:app --reload --port 8001

demo:
	uv run python -m scripts.demo_run

board-dry-run:
	uv run python -m scripts.setup_monday_board --dry-run
