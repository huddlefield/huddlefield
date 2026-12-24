"""The package's notices name every pinned dependency (ADR 0016)."""

import re
import tomllib
from pathlib import Path

ASSISTANT = Path(__file__).resolve().parents[1]


def test_notices_name_every_pinned_dependency():
    project = tomllib.loads((ASSISTANT / "pyproject.toml").read_text(encoding="utf-8"))["project"]
    notices = (ASSISTANT / "THIRD-PARTY-NOTICES.md").read_text(encoding="utf-8")
    assert "THIRD-PARTY-NOTICES.md" in project["license-files"]
    for pin in project["dependencies"]:
        name, version = re.fullmatch(r"([A-Za-z0-9_.-]+)==([^\s;]+)", pin).groups()
        assert re.search(rf"^\| {re.escape(name)} \| {re.escape(version)} \|", notices, re.MULTILINE), pin
