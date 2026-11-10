from functools import cache
from pathlib import Path

HERE = Path(__file__).parent


@cache
def load_prompt(name: str) -> str:
    return (HERE / name).read_text()


@cache
def system_prompt() -> str:
    return (HERE.parent / "instructions.md").read_text()
