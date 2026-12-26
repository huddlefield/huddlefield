import pytest
from support import stub_command

from huddlefield_assistant.__main__ import server_command
from huddlefield_assistant.names import (
    AmbiguousNameError,
    NamesError,
    People,
    fold,
    names_left_as_words,
    parse_people,
    read_people,
    with_codes,
    with_names,
)

LISTING = """Workspace 'demo', 3 people:
P1  Dana Lee  labels: "Dana Lee", "DL (Acme)"
P2  Sam Ortiz  labels: "Sam Ortiz"
P12  Priya | Acme  labels: "Priya"
"""
NAMES = {"P1": "Dana Lee", "P2": "Sam Ortiz", "P12": "Priya | Acme"}


def people(*rows):
    lines = [f'P{number}  {name}  labels: "{name}"' for number, name in enumerate(rows, start=1)]
    return People(*parse_people("\n".join(lines)), state="s")


def test_people_list_gives_each_pseudonym_its_name():
    assert parse_people(LISTING)[0] == NAMES


def test_people_who_share_a_name_keep_their_code():
    text = 'P1  Alex  labels: "a"\nP2  alex  labels: "b"\nP3  Kai  labels: "c"\n'
    assert parse_people(text)[0] == {"P1": "Alex (P1)", "P2": "alex (P2)", "P3": "Kai"}


@pytest.mark.parametrize(
    ("answer", "expected"),
    [
        ("**P1** spoke most, P1's share grew.", "**Dana Lee** spoke most, Dana Lee's share grew."),
        ("P1-P2 and P12", "Dana Lee-Sam Ortiz and Priya | Acme"),
        ("| P12 | 38% |", r"| Priya \| Acme | 38% |"),
        ("anon-1, P9, XP1, P1x and p1 stay", "anon-1, P9, XP1, P1x and p1 stay"),
    ],
)
def test_only_known_whole_pseudonyms_are_replaced(answer, expected):
    assert with_names(answer, NAMES) == expected


TEAM = people("Dana Lee", "Sam Ortiz", "Zoë Müller-Łuk", "Will Young", "Mark O'Brien", "Speaker 6")


@pytest.mark.parametrize(
    ("typed", "sent"),
    [
        ("How did Dana's share change?", "How did P1's share change?"),
        ("Dana Lee, dana  LEE, DANA and Lee", "P1, P1, P1 and P1"),
        ("Did Dana\nLee interrupt Ortiz?", "Did P1 interrupt P2?"),
        ("zoe muller-luk, Zoë and Zoe\u0308", "P3, P3 and P3"),
        ("Mark O\u2019Brien\u2019s and o'brien's turns", "P5\u2019s and P5's turns"),
        ("How long will it take young teams to mark progress?", "How long will it take young teams to mark progress?"),
        ("Did Will and Mark agree?", "Did P4 and P5 agree?"),
        ("Compare P1 with speaker 6", "Compare P1 with P6"),
        ("Danas, Samantha and Danna stay", "Danas, Samantha and Danna stay"),
    ],
)
def test_names_in_a_question_become_codes(typed, sent):
    assert with_codes(typed, TEAM) == sent


@pytest.mark.parametrize(
    ("name", "typed", "sent"),
    [
        ("Dana Lee (Acme)", "How was Dana Lee? And Lee at Acme?", "How was P1? And P1 at Acme?"),
        ("Dana Lee | Acme", "Dana Lee at Acme", "P1 at Acme"),
        ("Lee, Dana (Contoso)", "Dana, Dana Lee and Lee, Dana", "P1, P1 and P1"),
        ("Dr. Dana Lee Jr.", "Dana, Lee, Dana Lee and Dr. Dana Lee Jr.", "P1, P1, P1 and P1"),
        ("Dana Marie van der Berg", "Dana Berg, Marie and Dana van der Berg", "P1, P1 and P1 van der P1"),
        ("William (Bill) Young", "Did Bill or William Young talk?", "Did P1 or P1 talk?"),
        ("Ana Ruiz-Soto", "Ruiz, Ruiz-Soto and Ana Soto", "P1, P1 and P1"),
        ("dana.lee@example.com", "Dana Lee or dana.lee@example.com", "P1 or P1"),
        ("Speaker 6", "Which speaker talked 6 times, Speaker 6?", "Which speaker talked 6 times, P1?"),
        ("Minh Le", "Did Le talk?", "Did P1 talk?"),
        ("\uae40 \ubbfc\uc218", "\ubbfc\uc218\uac00 \uae40\ubbfc\uc218", "P1\uac00 P1"),
        ("\ubbfc\uc218", "\ubb38\uc11c \uc694\uc57d", "\ubb38\uc11c \uc694\uc57d"),
        ("Dana Lee", "Dana\uac00 \ub9d0\ud588\ub098", "P1\uac00 \ub9d0\ud588\ub098"),
        ("\u304b\u306a", "\u304c\u306a \u304b\u306a\u3055\u3093", "\u304c\u306a P1\u3055\u3093"),
    ],
)
def test_the_parts_of_a_real_meeting_name_are_recognized(name, typed, sent):
    assert with_codes(typed, people(name)) == sent


def test_a_shared_surname_is_settled_by_the_first_name_beside_it():
    assert with_codes("Dana Lee and Lee Park", people("Dana Marie Lee", "Lee Park")) == "P1 and P2"


def test_uncapitalized_words_that_are_also_names_are_reported():
    team = people("Will Young", "Mark Ng")
    typed = "how long will it take, and how did mark do? will young people talk?"
    assert with_codes(typed, team) == typed
    assert names_left_as_words(typed, team) == ["will", "mark", "will young"]
    assert names_left_as_words("Did Mark and will young talk?", team) == ["will young"]


def test_a_label_is_recognized_too():
    names, terms = parse_people(LISTING)
    assert with_codes("Did DL (Acme) or Priya lead?", People(names, terms, "s")) == "Did P1 or P12 lead?"


@pytest.mark.parametrize("typed", ["How was Dana?", "Did Lee talk?"])
def test_a_name_that_fits_two_people_is_refused_with_the_choices(typed):
    two = people("Dana Lee", "Dana Lee", "Lee Park")
    with pytest.raises(AmbiguousNameError, match=r"Dana Lee \(P1\), Dana Lee \(P2\)"):
        with_codes(typed, two)


def test_the_full_name_settles_a_shared_first_name():
    assert with_codes("Dana Lee and Dana Park", people("Dana Lee", "Dana Park")) == "P1 and P2"


def test_a_label_that_looks_like_a_code_never_redirects_a_typed_code():
    text = 'P1  Dana  labels: "P2", "p2"\nP2  Sam  labels: "Sam"\n'
    assert with_codes("How was P2?", People(*parse_people(text), "s")) == "How was P2?"


def test_folding_keeps_every_position():
    text = "Zoë İpek ß Łuk ﬁ Å\u0301"
    assert len(fold(text)) == len(text)


ONE = ("--people", 'P1__Dana__labels:_"Dana"/')


def read(*extra):
    return read_people(server_command(stub_command(*extra)), "demo", "x.db")


def test_the_state_changes_with_consent_and_with_people(tmp_path):
    consent = tmp_path / "consent.txt"
    consent.write_text("P1 group, role_profile", encoding="utf-8")
    first = read(*ONE, "--consent", str(consent))
    assert first.names == {"P1": "Dana"}
    assert read(*ONE, "--consent", str(consent)).state == first.state
    consent.write_text("P1 none withdrawn", encoding="utf-8")
    assert read(*ONE, "--consent", str(consent)).state != first.state
    assert read("--people", 'P2__Dana__labels:_"Dana"/').state != read(*ONE).state


@pytest.mark.parametrize(
    "extra",
    [
        (),
        ("--exit",),
        ("--people", "nobody_yet"),
        ("--people", 'P1__Dana__labels:_"Dana"/unreadable_person'),
        (*ONE, "--consent", "no-such-file"),
    ],
)
def test_unreadable_names_or_consent_are_one_fixed_error(extra):
    with pytest.raises(NamesError, match="could not be read"):
        read(*extra)


def test_a_missing_command_is_the_same_error():
    with pytest.raises(NamesError, match="could not be read"):
        read_people(server_command("no-such-huddlefield"), "demo", None)
