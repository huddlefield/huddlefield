"""Names on the coach's machine only (ADR 0013, rule 2): into codes before a question is sent, back into the answer.

The names come from `huddlefield people list`, never from the MCP server. They are in this process while a run is
going, so nothing here may reach the Agent SDK but the text `with_codes` returns. Per-result labels (anon-1) are never
resolved: those people agreed to group patterns only.

`QuestionNames` in src/Huddlefield.Privacy holds the same rules for `huddlefield ask` (ADR 0019): change both.
"""

import hashlib
import os
import re
import subprocess
import unicodedata
from collections import Counter
from collections.abc import Mapping
from dataclasses import dataclass

from .options import SERVER_ENV, ServerCommand

HEADER = re.compile(r"^Workspace '.*', ([0-9]+) (?:person|people):$", re.MULTILINE)
PERSON_LINE = re.compile(r"^(P[1-9][0-9]*)  (.+?)  labels: (.*)$")
"""One person in `people list`'s output (PeopleCommand.ListAsync): `P1  Dana Lee  labels: "Dana Lee", "Dana"`."""

LABEL = re.compile(r'"(.*?)"(?=, "|$)')
PSEUDONYM = re.compile(r"\bP[1-9][0-9]*\b")

ORDINARY_WORDS = frozenset(
    "an art bill chance chase day dawn drew faith frank grace grant hope hunter joy king lane long mark may miles page "
    "park price rich rose short sky so summer sunny will young".split()
)
"""Names that are also words: matched only with a capital, so "how long will it" stays (`names_left_as_words`)."""

NOT_NAMES = frozenset(
    "dr mr mrs ms mx miss prof professor sir jr sr ii iii iv phd md "
    "speaker guest participant attendee user host caller unknown room meeting team the and".split()
)
"""Words in a name or label that don't stand for the person: "Dr. Dana Lee Jr.", "Speaker 6"."""

PARTICLES = frozenset("al bin da de del della den der di du el la le of ten ter van von y".split())
"""Small words inside a surname. Only in lower case: Le and Van are also names."""

COMPANY = re.compile(r"(?:\s*[(\[][^()\[\]]*[)\]]|\s+[|\u2013\u2014-]\s.*|@\S+)+$")
"""What follows a name in a meeting label: "Dana Lee (Acme)", "Dana Lee | Acme", "dana.lee@example.com"."""

CODE_LIKE = re.compile(r"p[1-9][0-9]*|anon-[0-9]+")
"""A label that looks like a code must not turn a typed code into someone else's."""

UNSPACED = r"\u0e00-\u0e7f\u1100-\u11ff\u3040-\u30ff\u3130-\u318f\u3400-\u9fff\uac00-\ud7a3"
UNSPACED_LETTER = re.compile(f"[{UNSPACED}]")
"""Thai, Korean, Japanese and Chinese: other words are written right up against a name."""

LETTER = rf"[^\W{UNSPACED}]"
"""A letter that, next to a match, means it is part of a longer word."""

UNDECOMPOSED = str.maketrans("łøđıæœ\u2019\u2010\u2011", "lodiao'--")
"""Letters Unicode doesn't split into a base letter and an accent, and the typographic apostrophe and hyphens (one
character each, so positions stay the same)."""


class NamesError(Exception):
    """The names couldn't be read. The message is fixed: the CLI's own output can hold names and paths."""


class AmbiguousNameError(Exception):
    """A name in the question fits more than one person. The message is for the coach's screen only."""


@dataclass(frozen=True)
class People:
    names: Mapping[str, str]
    """Pseudonym to the name to show."""
    terms: Mapping[str, frozenset[str]]
    """Folded name, label, or word of one, to the pseudonyms it can mean."""
    state: str
    """A hash that changes when anyone's name, labels, pseudonym or newest consent record does."""


def fold(text: str) -> str:
    """Lower case without accents, one character for each one in `text`, so a match's position holds in both."""

    def one(char: str) -> str:
        # Only letters with a case: the first part of a Korean syllable or a Japanese kana is another letter.
        cased = unicodedata.category(char) in {"Lu", "Ll", "Lt"}
        lower = (unicodedata.normalize("NFD", char)[0] if cased else char).lower()
        return (lower if len(lower) == 1 else char).translate(UNDECOMPOSED)

    return "".join(map(one, text))


def parse_people(text: str) -> tuple[dict[str, str], dict[str, frozenset[str]]]:
    """Names to show, and terms to recognize. A name two people share is shown with its pseudonym, "Alex (P1)"."""
    people: dict[str, str] = {}
    terms: dict[str, set[str]] = {}
    for line in text.splitlines():
        if not (match := PERSON_LINE.match(line)):
            continue
        code, name, labels = match.groups()
        people[code] = name
        for known in (name, *LABEL.findall(labels)):
            for term in _terms(known):
                terms.setdefault(term, set()).add(code)
    shared = Counter(name.casefold() for name in people.values())
    shown = {code: f"{name} ({code})" if shared[name.casefold()] > 1 else name for code, name in people.items()}
    return shown, {term: frozenset(codes) for term, codes in terms.items()}


def _terms(known: str) -> set[str]:
    """The name as written, without its title or company, and each word of it that can stand for the person."""
    whole = " ".join(unicodedata.normalize("NFC", known).split())
    # A company or pronouns come last, "Dana Lee (Acme)"; a nickname stands in the middle, "William (Bill) Young".
    bare = COMPANY.sub("", whole).strip() or whole
    ordered = " ".join(reversed(bare.split(", "))) if bare.count(", ") == 1 else bare
    words = [
        word
        for word in (part.strip("()[]\"'\u201c\u201d") for part in re.split(r"[\s_.,/]+", ordered))
        if word and fold(word) not in NOT_NAMES and word not in PARTICLES
    ]
    singles = {piece for word in words for piece in (word, *word.split("-")) if sum(map(str.isalpha, piece)) > 1}
    named = " ".join(words) if singles else whole
    joined = {named.replace(" ", "")} if UNSPACED_LETTER.search(named) else set()
    # "Speaker 6" without "Speaker" is only "6", which would match every 6 in a question.
    return {
        folded
        for term in {whole, bare, *singles, *joined, *({named} if singles else ())}
        if (folded := fold(term)) and not CODE_LIKE.fullmatch(folded)
    }


def read_people(command: ServerCommand, team: str, db: str | None, *, timeout: float = 60.0) -> People:
    """Who each pseudonym is, and a hash of that and of everyone's newest consent. Free and local."""
    listing = _output(command, command.people_args(team, db), timeout)
    consent = _output(command, command.consent_args(team, db), timeout)
    names, terms = parse_people(listing)
    header = HEADER.search(listing)
    # A person this couldn't parse would go out uncoded without a word, so the count must match.
    if not names or header is None or int(header[1]) != len(names):
        raise NamesError("The names could not be read.")
    return People(names, terms, hashlib.sha256(f"{listing}\0{consent}".encode()).hexdigest())


def _output(command: ServerCommand, args: list[str], timeout: float) -> str:
    try:
        done = subprocess.run(
            [command.command, *args],
            capture_output=True,
            stdin=subprocess.DEVNULL,
            env={**os.environ, **SERVER_ENV},
            timeout=timeout,
            check=True,
        )
        return done.stdout.decode("utf-8-sig").replace("\r\n", "\n")
    except (OSError, subprocess.SubprocessError, UnicodeDecodeError) as error:
        raise NamesError("The names could not be read.") from error


def with_codes(question: str, people: People) -> str:
    """The question with every known name replaced by its pseudonym; the longest match wins ("Dana Lee" over "Dana").

    A misspelled name, or someone who isn't in the workspace, stays: the coach sees the result before it is sent.
    """
    question = unicodedata.normalize("NFC", question)
    parts: list[str] = []
    end = 0
    for start, stop, codes in _runs(question, people):
        if len(codes) > 1:
            choices = ", ".join(
                name if name.endswith(f"({code})") else f"{name} ({code})"
                for code, name in ((code, people.names[code]) for code in sorted(codes, key=lambda code: int(code[1:])))
            )
            raise AmbiguousNameError(f'"{question[start:stop]}" can mean {choices}. Use the full name or the code.')
        parts += [question[end:start], *codes]
        end = stop
    return "".join([*parts, question[end:]])


def names_left_as_words(question: str, people: People) -> list[str]:
    """Uncapitalized words that are also someone's name ("will", "mark"), which `with_codes` leaves as they are."""
    question = unicodedata.normalize("NFC", question)
    return list(dict.fromkeys(m[0] for m in _matches(question, people) if _is_word(m[0], question[m.start()])))


def _runs(question: str, people: People) -> list[tuple[int, int, frozenset[str]]]:
    """Where names stand and who each can be. Name words side by side are one person if they have one in common."""
    runs: list[tuple[int, int, frozenset[str]]] = []
    for match in _matches(question, people):
        if _is_word(match[0], question[match.start()]):
            continue
        codes = people.terms[" ".join(match[0].split())]
        if runs:
            start, stop, before = runs[-1]
            if question[stop : match.start()].isspace() and (both := before & codes):
                runs[-1] = (start, match.end(), both)
                continue
        runs.append((match.start(), match.end(), codes))
    return runs


def _matches(question: str, people: People) -> list[re.Match[str]]:
    if not people.terms:
        return []
    longest_first = sorted(people.terms, key=len, reverse=True)
    any_term = "|".join(r"\s+".join(map(re.escape, term.split(" "))) for term in longest_first)
    return list(re.finditer(rf"(?<!{LETTER})(?:{any_term})(?!{LETTER})", fold(question)))


def _is_word(folded: str, first: str) -> bool:
    return first.islower() and all(word in ORDINARY_WORDS for word in folded.split())


def with_names(answer: str, names: Mapping[str, str]) -> str:
    """The answer with each known pseudonym replaced; one the workspace doesn't have stays as it is."""

    def line_with_names(line: str) -> str:
        in_table = line.lstrip().startswith("|")

        def name(match: re.Match[str]) -> str:
            known = names.get(match[0], match[0])
            return known.replace("|", r"\|") if in_table else known

        return PSEUDONYM.sub(name, line)

    return "\n".join(line_with_names(line) for line in answer.split("\n"))
