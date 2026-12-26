"""Record one assistant run on the synthetic try-out store for the replay tests (PAID: ask before every run).

From the repo root, after `dotnet build` and
`pwsh -NoProfile -File scripts/new-tryout-store.ps1 -Force -Lens action-modes`:

    assistant/.venv/Scripts/python assistant/scripts/record_run.py

Always runs on team `tryout` in `.huddlefield/tryout.db`, never another store. Saves only a run that finished without
errors or denials, keeps the conversation messages only, replaces model ids with their names from lenses/models.json
(the only place ids live) and refuses to save if a try-out name or a model id is left. Writes
assistant/tests/recordings/debrief.json.
"""

import argparse
import json
import sys
from collections.abc import AsyncIterator
from pathlib import Path
from typing import Any

from claude_agent_sdk import AssistantMessage, ResultMessage, UserMessage, query

from huddlefield_assistant.__main__ import main
from huddlefield_assistant.recording import RecordingError, check_clean, dump

ROOT = Path(__file__).resolve().parents[2]
TEAM = "tryout"
DB = ".huddlefield/tryout.db"
HUDDLEFIELD = "dotnet run --project src/Huddlefield.Cli --no-build --"
MODELS = ROOT / "lenses" / "models.json"
OUTPUT = ROOT / "assistant" / "tests" / "recordings" / "debrief.json"
QUESTION = "Draft a debrief for the coach on how the team's last meetings went and what changed between them."

KEPT = (AssistantMessage, UserMessage, ResultMessage)
"""System messages carry local paths, the user's name in them, plugins and sockets; the tests don't need them."""


def scrub_model_ids(value: Any, names: dict[str, str]) -> Any:
    if isinstance(value, list):
        return [scrub_model_ids(item, names) for item in value]
    if isinstance(value, dict):
        return {names.get(key, key): scrub_model_ids(item, names) for key, item in value.items()}
    if isinstance(value, str):
        return names.get(value, value)
    return value


def prepare(messages: list[Any], models_file: Path) -> str:
    """The recording's text: a clean, finished run's conversation messages, model ids replaced by names."""
    result = messages[-1] if messages else None
    if not isinstance(result, ResultMessage) or result.is_error or not result.result or result.permission_denials:
        raise RecordingError("The run didn't finish cleanly; not saved.")
    ids = {model["id"]: model["name"] for model in json.loads(models_file.read_text(encoding="utf-8"))["models"]}
    kept = [message for message in messages if isinstance(message, KEPT)]
    text = json.dumps(scrub_model_ids(dump(kept), ids), indent=2, ensure_ascii=False) + "\n"
    check_clean(text, ids)
    return text


def main_record() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--model", default="sonnet", help="model name from lenses/models.json")
    parser.add_argument("--question", default=QUESTION)
    args = parser.parse_args()

    if Path.cwd().resolve() != ROOT:
        print("Run from the repo root.", file=sys.stderr)
        return 2

    recorded: list[Any] = []

    async def recording_query(**kwargs: Any) -> AsyncIterator[Any]:
        async for message in query(**kwargs):
            recorded.append(message)
            yield message

    argv = ["--team", TEAM, "--db", DB, "--huddlefield", HUDDLEFIELD, "--model", args.model, "--models", str(MODELS)]
    code = main([*argv, "--yes", args.question], recording_query)
    if code != 0:
        print("The run failed; the recording was not changed.", file=sys.stderr)
        return code
    try:
        text = prepare(recorded, MODELS)
    except RecordingError as error:
        print(error, file=sys.stderr)
        return 1
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    OUTPUT.write_text(text, encoding="utf-8", newline="\n")
    print(f"Saved {text.count(chr(10))} lines to {OUTPUT.relative_to(ROOT)}.", file=sys.stderr)
    return 0


if __name__ == "__main__":
    sys.exit(main_record())
