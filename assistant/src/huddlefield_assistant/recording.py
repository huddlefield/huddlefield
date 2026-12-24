"""A recorded run: the SDK's parsed message stream as JSON, so tests replay a real run without a model.

Each SDK dataclass becomes a dict tagged with its class name under `TAG`; plain dicts, lists and values stay as they
are. Recordings come only from the synthetic try-out store (scripts/record_run.py).
"""

import dataclasses
import re
from collections.abc import AsyncIterator, Iterable
from typing import Any

import claude_agent_sdk

TAG = "__sdk__"

TYPES: dict[str, type] = {
    name: value
    for name in dir(claude_agent_sdk)
    if name.endswith(("Message", "Block"))
    and isinstance(value := getattr(claude_agent_sdk, name), type)
    and dataclasses.is_dataclass(value)
}
"""The SDK's message and content-block dataclasses, by name: the only classes a recording can name (never options,
agent definitions or hooks)."""

TRYOUT_NAMES = re.compile(r"\b(Dana|Sam|Priya|Kai|Lee|Ortiz|Nair|Moreno|Park)\b")
"""The invented people in scripts/new-tryout-store.ps1 (keep in step with it); none may appear in a recording."""


class RecordingError(Exception):
    """A value the recording format doesn't know, or a recording that may not be kept."""


def check_clean(text: str, model_ids: Iterable[str]) -> None:
    """Refuse a recording that holds a try-out name or a model id anywhere (model ids live only in models.json)."""
    if TRYOUT_NAMES.search(text):
        raise RecordingError("The recording holds a try-out name.")
    if any(model_id in text for model_id in model_ids):
        raise RecordingError("The recording holds a model id.")


def dump(messages: Iterable[Any]) -> list[Any]:
    return [_dump(message) for message in messages]


def load(data: Iterable[Any]) -> list[Any]:
    return [_load(item) for item in data]


async def replay(messages: Iterable[Any]) -> AsyncIterator[Any]:
    for message in messages:
        yield message


def _dump(value: Any) -> Any:
    if dataclasses.is_dataclass(value) and not isinstance(value, type):
        name = type(value).__name__
        if TYPES.get(name) is not type(value):
            raise RecordingError(f"not an SDK type: {name}")
        fields = {field.name: _dump(getattr(value, field.name)) for field in dataclasses.fields(value) if field.init}
        return {TAG: name, **fields}
    if isinstance(value, list):
        return [_dump(item) for item in value]
    if isinstance(value, dict):
        if TAG in value:
            raise RecordingError(f"a plain dict uses the key {TAG}")
        return {key: _dump(item) for key, item in value.items()}
    if value is None or isinstance(value, str | int | float | bool):
        return value
    raise RecordingError(f"can't record a {type(value).__name__}")


def _load(value: Any) -> Any:
    if isinstance(value, list):
        return [_load(item) for item in value]
    if isinstance(value, dict):
        fields = {key: _load(item) for key, item in value.items() if key != TAG}
        if TAG not in value:
            return fields
        cls = TYPES.get(value[TAG]) if isinstance(value[TAG], str) else None
        if cls is None:
            raise RecordingError("unknown type in recording")
        return cls(**fields)
    return value
