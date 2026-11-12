"""Everything a node needs from the outside world, injected once when the graph is built."""
from collections.abc import Callable
from dataclasses import dataclass, field

from coordinator.audit import AuditSink, StdoutSink
from coordinator.clients.connectors import Connectors
from coordinator.config import Settings, get_settings
from specialists.compliance.agent import KycProvider


def _default_specialists() -> dict[str, Callable[[dict], dict]]:
    from specialists.dffe_interpreter.agent import run as dffe
    from specialists.factcheck.agent import run as factcheck
    from specialists.report.agent import run as report

    return {"dffe_interpreter": dffe, "factcheck": factcheck, "report": report}


@dataclass
class Deps:
    connectors: Connectors
    settings: Settings = field(default_factory=get_settings)
    audit: AuditSink = field(default_factory=StdoutSink)
    kyc: KycProvider | None = None  # None: the SearchWorks report route (service.ReportKyc). Tests inject one.
    specialists: dict[str, Callable[[dict], dict]] = field(default_factory=_default_specialists)

    def __post_init__(self) -> None:
        from coordinator.clients.connectors import signed

        self.connectors = signed(self.connectors)  # every comment carries the agent marker
