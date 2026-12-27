"""`python -m huddlefield_assistant --team <team> [--db <path>] "question"` (paid: one Agent SDK run per question).

Names in the question become codes (P1) on this computer; the coded question is shown and sent only once you press
Enter. The answer shows names again (`--codes` leaves the codes in), and you can ask follow-ups until an empty line.
`--yes` sends one question without asking, for scripts. `--check-only` runs only the free startup check against the
server. Exit codes: 0 done, 1 the last run failed, 2 setup problem (key, model name, server check, or with `--yes` a
name that can't be turned into a code).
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

from .conversation import Conversation
from .models import DEFAULT_MODEL, ModelError, default_models_file, resolve_model
from .names import AmbiguousNameError, NamesError, People, names_left_as_words, read_people, with_codes, with_names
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
    parser.add_argument("--yes", action="store_true", help="send one question without asking first (paid; for scripts)")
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


class Assistant:
    """One conversation: every question is its own paid run with its own caps, and no name ever reaches the SDK."""

    def __init__(self, args: argparse.Namespace, server: ServerCommand, options: Any, query_fn: QueryFn) -> None:
        self._args = args
        self._server = server
        self._options = options
        self._query_fn = query_fn
        self._people: People | None = None
        self._conversation = Conversation()
        self._total_cost = 0.0
        self._asked = 0

    def once(self) -> int:
        """`--yes`: send the question without asking, print the answer, stop."""
        try:
            self._people = self._read_people()
            question = with_codes(self._args.question, self._people)
        except (NamesError, AmbiguousNameError) as error:
            _say(f"{error} Nothing was sent.")
            return 2
        if words := names_left_as_words(self._args.question, self._people):
            _say(f"{_name_or_word(words)} Nothing was sent.")
            return 2
        _say(f"Sending: {question}")
        return self._ask(question)

    def talk(self) -> int:
        """Ask before every send, then take follow-ups until an empty line."""
        code = 0
        typed = self._args.question
        while typed:
            question = self._approved(typed)
            if question is not None:
                code = self._ask(question)
                if code == KEY_REJECTED:
                    return 1
            typed = _read_line(
                "\nAsk a follow-up, or press Enter to finish: "
                if len(self._conversation)
                else "\nAsk a question, or press Enter to finish: "
            )
        return code

    def _approved(self, typed: str) -> str | None:
        """The coded question once the coach has seen it and pressed Enter; None if it isn't to be sent."""
        self._refresh()
        while True:
            if self._people is None:
                # Sending it anyway could send a name (rule 2), and the coach may press Enter out of habit.
                _say("The names could not be read, so nothing was sent.")
                return None
            try:
                question = with_codes(typed, self._people)
            except AmbiguousNameError as error:
                _say(f"{error} Nothing was sent.")
                return None
            if words := names_left_as_words(typed, self._people):
                _say(_name_or_word(words))
            earlier = len(self._conversation)
            with_earlier = f" (with the last {earlier} coded {_exchanges(earlier)})" if earlier else ""
            _say(f"Will send{with_earlier}: {question}")
            # Only an Enter pressed after the coded question is on screen counts; an earlier one is dropped.
            _discard_typed()
            answer = _read_line("Press Enter to send it (paid), or type n to cancel: ")
            if answer is None or answer.casefold() not in {"", "y", "yes"}:
                _say("Not sent.")
                return None
            # Consent can be withdrawn while this waits, so look again before anything earlier is sent.
            if not earlier or not self._refresh():
                return question

    def _refresh(self) -> bool:
        """Read the people again; if anything about them changed, forget the conversation. True if it was forgotten."""
        before = self._people
        try:
            self._people = self._read_people()
        except NamesError:
            self._people = None
        unchanged = before is not None and self._people is not None and before.state == self._people.state
        if unchanged or not len(self._conversation):
            return False
        self._conversation.clear()
        _say(
            "Someone's consent, name or code changed, or couldn't be checked, so the earlier questions and answers "
            "are forgotten. Ask this one so that it makes sense on its own."
        )
        return True

    def _read_people(self) -> People:
        return read_people(self._server, self._args.team, self._args.db)

    def _ask(self, question: str) -> int:
        result, code = asyncio.run(self._run(self._conversation.prompt(question)))
        if result is not None and result.total_cost_usd is not None:
            self._total_cost += result.total_cost_usd
            self._asked += 1
            total = f" (total so far: ${self._total_cost:.4f})" if self._asked > 1 else ""
            _say(f"Cost: ${result.total_cost_usd:.4f}{total}")
        if code != 0:
            return code
        if result is None or result.is_error or not result.result:
            _say("The assistant run did not finish.")
            return 1
        self._conversation.add(question, result.result)
        answer = result.result
        if not self._args.codes and self._people is not None:
            answer = with_names(answer, self._people.names)
        print(answer, flush=True)
        return 0

    async def _run(self, prompt: str) -> tuple[ResultMessage | None, int]:
        result: ResultMessage | None = None
        try:
            async for message in self._query_fn(prompt=prompt, options=self._options):
                if isinstance(message, ResultMessage):
                    result = message
        except ClaudeSDKError as error:
            # SDK error text can carry CLI output; keep the messages fixed.
            if isinstance(error, ResultError) and error.api_error_status == 401:
                _say(
                    f"Anthropic didn't accept the API key in {API_KEY_VARIABLE}. Create a new key in the Claude "
                    "Console, save it under that name and open a new terminal."
                )
                return result, KEY_REJECTED
            _say("The assistant run failed before it finished.")
            return result, 1
        return result, 0


KEY_REJECTED = 3
"""Inside this module only: no later question can work either, so the conversation ends (exit code 1)."""


def _name_or_word(words: list[str]) -> str:
    listed = ", ".join(f'"{word}"' for word in words)
    return f"Left as an ordinary word: {listed}. If you mean the person, use the full name with capitals, or the code."


def _exchanges(count: int) -> str:
    return "question and answer" if count == 1 else "questions and answers"


def _say(text: str) -> None:
    print(text, file=sys.stderr, flush=True)


def _discard_typed() -> None:
    """Drop what was typed in the terminal but not read yet."""
    if os.name == "nt":
        import msvcrt

        while msvcrt.kbhit():
            msvcrt.getwch()
    else:
        import termios

        termios.tcflush(sys.stdin, termios.TCIFLUSH)


def _read_line(prompt: str) -> str | None:
    """A trimmed line from the coach, or None at the end of input. The prompt goes to stderr: stdout is the answer."""
    print(prompt, end="", file=sys.stderr, flush=True)
    try:
        return input().strip()
    except EOFError:
        return None


def run(args: argparse.Namespace, query_fn: QueryFn = query) -> int:
    try:
        server = server_command(args.huddlefield)
        model = None if args.check_only else resolve_model(args.model, args.models or default_models_file())
        options = (
            None
            if args.check_only
            else build_options(team=args.team, db=args.db, server=server, model=model, environ=os.environ)
        )
        asyncio.run(check_server(server, args.team, args.db))
    except ValueError:
        _say("--huddlefield must be a command, e.g. huddlefield.")
        return 2
    except (ModelError, MissingApiKeyError, ServerCheckError) as error:
        _say(str(error))
        return 2

    if args.check_only:
        _say("The Huddlefield MCP server offers exactly the expected tools.")
        return 0

    assistant = Assistant(args, server, options, query_fn)
    if args.yes:
        return 1 if (code := assistant.once()) == KEY_REJECTED else code
    if not sys.stdin.isatty():
        _say("There is no terminal to ask before sending. Add --yes to send the question without asking.")
        return 2
    return assistant.talk()


def main(argv: Sequence[str] | None = None, query_fn: QueryFn = query) -> int:
    # Answers can hold characters a redirected Windows console code page can't encode.
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8")
    try:
        return run(parse_args(argv), query_fn)
    except KeyboardInterrupt:
        _say("\nStopped.")
        return 130


if __name__ == "__main__":
    sys.exit(main())
