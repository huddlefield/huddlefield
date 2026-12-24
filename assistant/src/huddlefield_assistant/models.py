"""Model ids come from lenses/models.json, the only place they live (CLAUDE.md)."""

import json
from pathlib import Path

DEFAULT_MODEL = "sonnet"


def default_models_file() -> Path:
    """The copy packed into the wheel (scripts/build_dist.py), else the checkout's lenses/models.json, else the
    current folder's (an install of the source tree that skipped build_dist.py, run from the repo root)."""
    packaged = Path(__file__).with_name("models.json")
    if packaged.is_file():
        return packaged
    checkout = Path(__file__).resolve().parents[3] / "lenses" / "models.json"
    if checkout.is_file():
        return checkout
    return Path.cwd() / "lenses" / "models.json"


class ModelError(Exception):
    """The models file is missing or unreadable, or the name isn't in it."""


def resolve_model(name: str, models_file: Path) -> str:
    """The model id for `name` in `models_file`."""
    try:
        entries = json.loads(models_file.read_text(encoding="utf-8"))["models"]
    except (OSError, ValueError, KeyError, TypeError) as error:
        raise ModelError("The models file can't be read.") from error
    if not isinstance(entries, list):
        raise ModelError("The models file can't be read.")

    for entry in entries:
        if isinstance(entry, dict) and entry.get("name") == name and isinstance(entry.get("id"), str):
            return entry["id"]
    raise ModelError("That model name isn't in the models file.")
