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
    "art bill chance chase day dawn drew faith frank grace grant hope hunter joy king lane long mark may "
    "miles page park price rich rose short sky summer sunny will young best black brown gray green love "
    "white".split()
)
"""Names that are also words: matched only with a capital, so "how long will it" stays (`names_left_as_words`)."""

FUNCTION_WORDS = frozenset(
    "a an and any are as at be but by can do for from go had has he her him his how i if in is it me my "
    "no not of on or our see she so that the their them they this to up us was we who why you your".split()
)
"""Also names or parts of one (Do, He, In-ho), but in nearly every question: in lower case they stay without a word."""

NOT_NAMES = frozenset(
    "dr mr mrs ms mx miss prof professor sir jr sr ii iii iv phd md speaker guest participant attendee "
    "user host caller unknown room meeting team the and iphone ipad android phone tablet laptop macbook "
    "desktop pc".split()
)
"""Words in a name or label that don't stand for the person: "Dr. Dana Lee Jr.", "Speaker 6", "Dana's iPhone"."""

SUBJECT = re.compile(
    r"\s+(?:P[1-9][0-9]*|(?i:"
    "the|a|an|this|that|these|those|they|he|she|it|we|you|i|there|his|her|their|our|my|your|everyone|"
    "everybody|anyone|anybody|someone|somebody|people|each|every|all|any|both"
    r"))(?![^\W_])"
)
"""What makes the word before it a verb: "Will the team...", "May P2..."."""

CODE_AFTER_NAME = re.compile(r"\s*\((P[1-9][0-9]*)\)")
POSSESSIVE = re.compile("['\u2019][sS]$")

PARTICLES = frozenset("al bin da de del della den der di du el la le of ten ter van von y".split())
"""Small words inside a surname. Only in lower case: Le and Van are also names."""

COMPANY = re.compile(
    r"(?:\s*[(\[][^()\[\]]*[)\]]|@[^\s@()\[\]]*)*(?:\s*[(\[][^()\[\]]*[)\]]|\s+[|\u2013\u2014-]\s.*|@\S*)$"
)
"""What follows a name in a meeting label: "Dana Lee (Acme)", "Dana Lee | Acme", "dana.lee@example.com". Only the last
part may hold anything, so a crafted label can't make the match take forever."""

CODE = re.compile(r"(?<![^\W_])(?:p[1-9][0-9]*|anon-[0-9]+)(?![^\W_])")

UNSPACED = r"\u0e00-\u0e7f\u1100-\u11ff\u3040-\u30ff\u3130-\u318f\u3400-\u9fff\uac00-\ud7a3"
UNSPACED_LETTER = re.compile(f"[{UNSPACED}]")
"""Thai, Korean, Japanese and Chinese: other words are written right up against a name."""

LETTER = rf"[^\W_{UNSPACED}]"
"""A letter that, next to a match, means it is part of a longer word. Not the underscore: "_Dana_"."""

UNDECOMPOSED = str.maketrans("łøđıæœς\u2019\u2010\u2011", "lodiaoσ'--")
"""Letters Unicode doesn't split into a base letter and an accent, the sigma that ends a Greek word, and the typographic
apostrophe and hyphens (one character each, so positions stay the same)."""

EXPANDED = str.maketrans({"æ": "ae", "Æ": "Ae", "œ": "oe", "Œ": "Oe", "ß": "ss", "\u1e9e": "ss"})
ALL_EXPANDED = str.maketrans(
    {"ø": "oe", "Ø": "Oe", "ö": "oe", "Ö": "Oe", "ü": "ue", "Ü": "Ue", "ä": "ae", "Ä": "Ae", "å": "aa", "Å": "Aa"}
)
"""How people without the letter on their keyboard type it: Kjaer for Kjær, Strauss for Strauß, Mueller for Müller."""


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
    return fold_with_positions(text)[0]


def fold_with_positions(text: str) -> tuple[str, list[int]]:
    """Lower case without accents, and where each folded character stood in `text` (the end closes the list)."""
    folded: list[str] = []
    positions: list[int] = []
    after_cased = False
    for position, char in enumerate(text):
        # An accent that has no composed form with its letter is dropped like any other. Marks in scripts without case
        # (Arabic, Hindi) are vowels, not accents, and stay.
        category = unicodedata.category(char)
        if category == "Mn" and after_cased:
            continue
        # Only letters with a case: the first part of a Korean syllable or a Japanese kana is another letter.
        after_cased = category in {"Lu", "Ll", "Lt"}
        lower = (unicodedata.normalize("NFD", char)[0] if after_cased else char).lower()
        folded.append((lower if len(lower) == 1 else char).translate(UNDECOMPOSED))
        positions.append(position)
    return "".join(folded), [*positions, len(text)]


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
    words, singles = _name_words(ordered)
    if not singles:
        # "Guest (Dana Lee)", "Room 4 | Dana Lee": the name is in the part that was cut off.
        words, singles = _name_words(whole)
    # Not a lone letter, number or word like "Guest": it would match ordinary words in a question.
    kept = {term for term in (whole, bare) if " " in term or UNSPACED_LETTER.search(term) or _name_words(term)[1]}
    named = " ".join(words) if singles else whole
    joined = {named.replace(" ", "")} if UNSPACED_LETTER.search(named) else set()
    # "Speaker 6" without "Speaker" is only "6", which would match every 6 in a question.
    return {
        folded
        for term in {*kept, *singles, *joined, *({named} if singles else ())}
        for spelling in (term, term.translate(EXPANDED), term.translate(EXPANDED).translate(ALL_EXPANDED))
        if (folded := fold(spelling)) and not _is_code(folded)
    }


def _name_words(label: str) -> tuple[list[str], list[str]]:
    """The words of a label that can stand for the person, and each part of a hyphenated one."""
    parts = (part.strip("()[]\"'\u201c\u201d") for part in re.split(r"[\s_.,/]+", label))
    words = [
        word
        for word in (POSSESSIVE.sub("", part) for part in parts)
        if word and fold(word) not in NOT_NAMES and word not in PARTICLES
    ]
    return words, [piece for word in words for piece in (word, *word.split("-")) if sum(map(str.isalpha, piece)) > 1]


def _is_code(term: str) -> bool:
    """A label that is only a code ("P2", "(P2)", "P2's") must not turn a typed code into someone else's."""
    return bool(CODE.search(term)) and sum(map(str.isalpha, CODE.sub("", term))) < 2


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
    """Words that are also someone's name and that `with_codes` leaves as they are: uncapitalized ("mark"), or first in
    a sentence and used as a word ("Will Dana..."). The coach decides whether one was meant as the person."""
    matches = _matches(unicodedata.normalize("NFC", question), people)
    return list(dict.fromkeys(term for _, _, term, use in matches if use == WORD))


NAME, WORD, COMMON_WORD = "name", "word", "common word"
"""How a match is used; the coach is told about a WORD, a COMMON_WORD is too frequent to mention."""


def _runs(question: str, people: People) -> list[tuple[int, int, frozenset[str]]]:
    """Where names stand and who each can be. Name words side by side are one person if they have one in common."""
    runs: list[tuple[int, int, frozenset[str]]] = []
    for start, end, term, use in _matches(question, people):
        if use != NAME:
            continue
        codes = people.terms[term]
        if runs:
            first, stop, before = runs[-1]
            if question[stop:start].isspace() and (both := before & codes):
                runs[-1] = (first, end, both)
                continue
        runs.append((start, end, codes))
    # "Dana Lee (P1)", as an answer shows people who share a name: the code settles who it is.
    return [
        (start, after.end(), frozenset({after[1]}))
        if (after := CODE_AFTER_NAME.match(question, end)) and after[1] in codes
        else (start, end, codes)
        for start, end, codes in runs
    ]


def _matches(question: str, people: People) -> list[tuple[int, int, str, str]]:
    """Each term found: where it stands in `question`, the term, and how it is used."""
    if not people.terms:
        return []
    longest_first = sorted(people.terms, key=len, reverse=True)
    any_term = "|".join(r"\s+".join(map(re.escape, term.split(" "))) for term in longest_first)
    folded, positions = fold_with_positions(question)
    found = [
        (positions[match.start()], positions[match.end()], " ".join(match[0].split()))
        for match in re.finditer(rf"(?<!{LETTER})(?:{any_term})(?!{LETTER})", folded)
    ]
    return [
        (*match, _use(question, match, following, people))
        for match, following in zip(found, [*found[1:], None], strict=False)
    ]


Found = tuple[int, int, str]


def _use(question: str, match: Found, following: Found | None, people: People) -> str:
    start, _, term = match
    words = term.split()
    if _is_lower_case(question, match):
        if all(word in FUNCTION_WORDS for word in words):
            return COMMON_WORD
        return WORD if all(map(_is_also_a_word, words)) else NAME
    # A capital that only starts the sentence: "Will Dana speak more?", "Do they agree?". "Will spoke most" is the name.
    starts = len(words) == 1 and _is_also_a_word(term) and _starts_sentence(question, start)
    return WORD if starts and (term in FUNCTION_WORDS or _subject_follows(question, match, following, people)) else NAME


def _subject_follows(question: str, match: Found, following: Found | None, people: People) -> bool:
    _, end, term = match
    if SUBJECT.match(question, end):
        return True
    return (
        following is not None
        and question[end : following[0]].isspace()
        and not (_is_lower_case(question, following) and all(map(_is_also_a_word, following[2].split())))
        and not people.terms[following[2]] & people.terms[term]
    )


def _starts_sentence(question: str, start: int) -> bool:
    for char in reversed(question[:start]):
        if char in ".!?:;\n":
            return True
        if not char.isspace() and char not in "\"'(\u201c\u2018":
            return False
    return True


def _is_also_a_word(word: str) -> bool:
    return word in ORDINARY_WORDS or word in FUNCTION_WORDS


def _is_lower_case(question: str, match: Found) -> bool:
    return all(word[0].islower() for word in question[match[0] : match[1]].split())


def with_names(answer: str, names: Mapping[str, str]) -> str:
    """The answer with each known pseudonym replaced; one the workspace doesn't have stays as it is."""

    def line_with_names(line: str) -> str:
        in_table = line.lstrip().startswith("|")

        def name(match: re.Match[str]) -> str:
            known = names.get(match[0], match[0])
            return known.replace("|", r"\|") if in_table else known

        return PSEUDONYM.sub(name, line)

    return "\n".join(line_with_names(line) for line in answer.split("\n"))
