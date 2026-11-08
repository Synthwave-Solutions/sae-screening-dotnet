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


class PostgresSink:
    """The audit table (technical plan, section 5). Same database as the checkpointer."""

    DDL = """CREATE TABLE IF NOT EXISTS audit_log (
        id BIGSERIAL PRIMARY KEY, thread_id TEXT, node TEXT, status TEXT, ts TIMESTAMPTZ,
        latency_ms DOUBLE PRECISION, input JSONB, output JSONB, error TEXT)"""

    def __init__(self, url: str) -> None:
        from psycopg_pool import ConnectionPool

        self._pool = ConnectionPool(url, kwargs={"autocommit": True}, open=True)
        with self._pool.connection() as conn:
            conn.execute(self.DDL)

    def write(self, record: dict) -> None:
        with self._pool.connection() as conn:
            conn.execute(
                "INSERT INTO audit_log (thread_id, node, status, ts, latency_ms, input, output, error) "
                "VALUES (%s, %s, %s, %s, %s, %s, %s, %s)",
                (record.get("thread_id"), record["node"], record.get("status"), record["timestamp"],
                 record.get("latency_ms"), json.dumps(record.get("input"), default=str),
                 json.dumps(record.get("output"), default=str), record.get("error")),
            )


class TeeSink:
    def __init__(self, *sinks: AuditSink) -> None:
        self.sinks = sinks

    def write(self, record: dict) -> None:
        for s in self.sinks:
            s.write(record)


def make_sink(postgres_url: str = "") -> AuditSink:
    return TeeSink(StdoutSink(), PostgresSink(postgres_url)) if postgres_url else StdoutSink()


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
