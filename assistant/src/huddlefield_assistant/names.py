"""Puts names into a finished answer, on the coach's machine only (ADR 0013, rule 2).

The names come from `huddlefield people list`, read after the run has ended: no stored name is in this process while
anything is sent to a model. Per-result labels (anon-1) stay as they are: those people agreed to group patterns only.
"""

import os
import re
import subprocess
from collections import Counter
from collections.abc import Mapping

from .options import SERVER_ENV, ServerCommand

PERSON_LINE = re.compile(r"^(P[1-9][0-9]*)  (.+?)  labels: ")
"""One person in `people list`'s output (PeopleCommand.ListAsync): `P1  Dana Lee  labels: "Dana Lee"`."""

PSEUDONYM = re.compile(r"\bP[1-9][0-9]*\b")


class NamesError(Exception):
    """The names couldn't be read. The message is fixed: the CLI's own output can hold names and paths."""


def parse_people(text: str) -> dict[str, str]:
    """Pseudonym to display name; a name two people share keeps its pseudonym, "Alex (P1)", to tell them apart."""
    people = dict(match.groups() for line in text.splitlines() if (match := PERSON_LINE.match(line)))
    shared = Counter(name.casefold() for name in people.values())
    return {code: f"{name} ({code})" if shared[name.casefold()] > 1 else name for code, name in people.items()}


def read_names(command: ServerCommand, team: str, db: str | None, *, timeout: float = 60.0) -> dict[str, str]:
    try:
        done = subprocess.run(
            [command.command, *command.people_args(team, db)],
            capture_output=True,
            stdin=subprocess.DEVNULL,
            env={**os.environ, **SERVER_ENV},
            timeout=timeout,
            check=True,
        )
        names = parse_people(done.stdout.decode("utf-8-sig"))
    except (OSError, subprocess.SubprocessError, UnicodeDecodeError) as error:
        raise NamesError("The names could not be read, so this answer shows codes.") from error
    if not names:
        raise NamesError("The names could not be read, so this answer shows codes.")
    return names


def with_names(answer: str, names: Mapping[str, str]) -> str:
    """The answer with each known pseudonym replaced; one the workspace doesn't have stays as it is."""

    def line_with_names(line: str) -> str:
        in_table = line.lstrip().startswith("|")

        def name(match: re.Match[str]) -> str:
            known = names.get(match[0], match[0])
            return known.replace("|", r"\|") if in_table else known

        return PSEUDONYM.sub(name, line)

    return "\n".join(line_with_names(line) for line in answer.split("\n"))
