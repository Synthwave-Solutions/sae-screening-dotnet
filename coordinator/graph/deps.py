"""Everything a node needs from the outside world, injected once when the graph is built."""
from collections.abc import Callable
from dataclasses import dataclass, field

from coordinator.audit import AuditSink, StdoutSink
from coordinator.clients.connectors import Connectors
from coordinator.config import Settings, get_settings
from specialists.compliance.agent import KycProvider, NoKycHits


def _default_specialists() -> dict[str, Callable[[dict], dict]]:
    from specialists.dffe_interpreter.agent import run as dffe
    from specialists.factcheck.agent import run as factcheck
    from specialists.report.agent import run as report
    from specialists.spatial.agent import run as spatial

    return {"spatial": spatial, "dffe_interpreter": dffe, "factcheck": factcheck, "report": report}


@dataclass
class Deps:
    connectors: Connectors
    settings: Settings = field(default_factory=get_settings)
    audit: AuditSink = field(default_factory=StdoutSink)
    kyc: KycProvider = field(default_factory=NoKycHits)
    specialists: dict[str, Callable[[dict], dict]] = field(default_factory=_default_specialists)
