"""Per-node audit log: thread_id, node, input, output, timestamp, latency (technical plan, section 5).

Every node is wrapped by `audited`. The sink is pluggable: stdout JSON now, an Azure SQL table later.
"""
import json
import time
from collections.abc import Callable
from datetime import UTC, datetime
from functools import wraps
from typing import Any, Protocol


class AuditSink(Protocol):
    def write(self, record: dict) -> None: ...


class StdoutSink:
    def write(self, record: dict) -> None:
        print(json.dumps(record, default=str), flush=True)


class MemorySink:
    def __init__(self) -> None:
        self.records: list[dict] = []

    def write(self, record: dict) -> None:
        self.records.append(record)


def _summary(value: Any, limit: int = 2000) -> Any:
    text = json.dumps(value, default=str)
    return value if len(text) <= limit else text[:limit] + "...(truncated)"


def audited(node_name: str, sink: AuditSink) -> Callable:
    def deco(fn: Callable) -> Callable:
        @wraps(fn)
        def wrapper(state: dict, *args, **kwargs):
            started = time.perf_counter()
            record = {
                "thread_id": state.get("screening_id"),
                "node": node_name,
                "timestamp": datetime.now(UTC).isoformat(),
                "input": _summary({k: v for k, v in state.items() if k != "events"}),
            }
            try:
                out = fn(state, *args, **kwargs)
                record["output"] = _summary(out)
                record["status"] = "ok"
                return out
            except Exception as exc:  # GraphInterrupt is re-raised untouched below
                if type(exc).__name__ == "GraphInterrupt":
                    record["status"] = "waiting_for_human"
                    raise
                record["status"] = "error"
                record["error"] = repr(exc)
                raise
            finally:
                record["latency_ms"] = round((time.perf_counter() - started) * 1000, 1)
                sink.write(record)

        return wrapper

    return deco
