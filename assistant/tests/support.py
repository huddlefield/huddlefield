"""Helpers shared by the test modules (on sys.path through `pythonpath` in pyproject.toml)."""

import shlex
import sys
from pathlib import Path

STUB = str(Path(__file__).with_name("stub_server.py"))
REPO_MODELS = str(Path(__file__).resolve().parents[2] / "lenses" / "models.json")


def stub_command(*extra: str) -> str:
    """The `--huddlefield` command that starts the stub MCP server with these arguments."""
    return (
        shlex.join([sys.executable, "-I", STUB, *extra])
        if sys.platform != "win32"
        else " ".join(f'"{part}"' if " " in part else part for part in [sys.executable, "-I", STUB, *extra])
    )
