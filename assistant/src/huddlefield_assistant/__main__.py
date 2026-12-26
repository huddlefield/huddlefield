"""`python -m huddlefield_assistant --team <team> [--db <path>] "question"` (paid: one Agent SDK run per question).

The answer shows people's names, put in on this computer after the run; Claude only sees codes (P1). `--codes` leaves
the codes in. In the question, write the code, not the name: the question is sent as typed.
`--check-only` runs only the free startup check against the server. Exit codes: 0 done, 1 the run failed,
2 setup problem (key, model name, server check).
"""

import argparse
import asyncio
import os
import shlex
import sys
from collections.abc import AsyncIterator, Callable, Sequence
from pathlib import Path
from typing import Any

from claude_agent_sdk import ClaudeSDKError, ResultError, ResultMessage, query

from .models import DEFAULT_MODEL, ModelError, default_models_file, resolve_model
from .names import NamesError, read_names, with_names
from .options import API_KEY_VARIABLE, MissingApiKeyError, ServerCommand, build_options
from .server_check import ServerCheckError, check_server


def parse_args(argv: Sequence[str] | None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(prog="huddlefield-assistant", description=__doc__)
    parser.add_argument("question", nargs="?", help="what to ask about the team's stored meetings")
    parser.add_argument("--team", required=True, help="the workspace `huddlefield mcp` serves")
    parser.add_argument("--db", help="store path passed to `huddlefield mcp --db`")
    parser.add_argument(
        "--huddlefield",
        default="huddlefield",
        help="command that runs the Huddlefield CLI, e.g. "
        '"dotnet run --project src/Huddlefield.Cli --no-build --" from the repo (default: huddlefield)',
    )
    parser.add_argument("--model", default=DEFAULT_MODEL, help="model name from the models file (default: sonnet)")
    parser.add_argument(
        "--models",
        type=Path,
        default=None,
        help="path to models.json (default: the copy installed with the assistant, or lenses/models.json in the repo)",
    )
    parser.add_argument("--codes", action="store_true", help="show people as codes (P1) instead of names")
    parser.add_argument("--check-only", action="store_true", help="only check the server's tools (free)")
    args = parser.parse_args(argv)
    if not args.check_only and not args.question:
        parser.error("a question is required unless --check-only is given")
    return args


def server_command(text: str) -> ServerCommand:
    parts = shlex.split(text, posix=os.name != "nt")
    # Windows mode keeps the quotes around a quoted part ("C:\Program Files\dotnet\dotnet.exe"), single or double
    # (PowerShell users often write single); drop them. POSIX mode has removed them already.
    if os.name == "nt":
        parts = [part[1:-1] if len(part) >= 2 and part[0] == part[-1] and part[0] in "\"'" else part for part in parts]
    if not parts:
        raise ValueError("empty --huddlefield")
    return ServerCommand(command=parts[0], prefix=tuple(parts[1:]))


QueryFn = Callable[..., AsyncIterator[Any]]
"""`claude_agent_sdk.query`, or a stand-in with the same keyword arguments (a replayed recording in tests)."""


async def run(args: argparse.Namespace, query_fn: QueryFn = query) -> int:
    try:
        server = server_command(args.huddlefield)
        model = None if args.check_only else resolve_model(args.model, args.models or default_models_file())
        options = (
            None
            if args.check_only
            else build_options(team=args.team, db=args.db, server=server, model=model, environ=os.environ)
        )
        await check_server(server, args.team, args.db)
    except ValueError:
        print("--huddlefield must be a command, e.g. huddlefield.", file=sys.stderr)
        return 2
    except (ModelError, MissingApiKeyError, ServerCheckError) as error:
        print(error, file=sys.stderr)
        return 2

    if args.check_only:
        print("The Huddlefield MCP server offers exactly the expected tools.", file=sys.stderr)
        return 0

    result: ResultMessage | None = None
    try:
        async for message in query_fn(prompt=args.question, options=options):
            if isinstance(message, ResultMessage):
                result = message
    except ClaudeSDKError as error:
        # SDK error text can carry CLI output; keep the messages fixed.
        if isinstance(error, ResultError) and error.api_error_status == 401:
            print(
                f"Anthropic didn't accept the API key in {API_KEY_VARIABLE}. Create a new key in the Claude Console, "
                "save it under that name and open a new terminal.",
                file=sys.stderr,
            )
        else:
            print("The assistant run failed before it finished.", file=sys.stderr)
        return 1

    if result is not None and result.total_cost_usd is not None:
        print(f"Cost: ${result.total_cost_usd:.4f}", file=sys.stderr)
    if result is None or result.is_error or not result.result:
        print("The assistant run did not finish.", file=sys.stderr)
        return 1
    answer = result.result
    if not args.codes:
        try:
            # Only now, with the run over: no stored name is in this process while anything is sent to a model.
            answer = with_names(answer, read_names(server, args.team, args.db))
        except NamesError as error:
            print(error, file=sys.stderr)
    print(answer)
    return 0


def main(argv: Sequence[str] | None = None, query_fn: QueryFn = query) -> int:
    # Answers can hold characters a redirected Windows console code page can't encode.
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8")
    return asyncio.run(run(parse_args(argv), query_fn))


if __name__ == "__main__":
    sys.exit(main())
