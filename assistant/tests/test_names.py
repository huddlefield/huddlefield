import pytest
from support import stub_command

from huddlefield_assistant.__main__ import server_command
from huddlefield_assistant.names import NamesError, parse_people, read_names, with_names

LISTING = """Workspace 'demo', 3 people:
P1  Dana Lee  labels: "Dana Lee", "Dana"
P2  Sam Ortiz  labels: "Sam Ortiz"
P12  Priya | Acme  labels: "Priya"
"""
NAMES = {"P1": "Dana Lee", "P2": "Sam Ortiz", "P12": "Priya | Acme"}


def test_people_list_gives_each_pseudonym_its_name():
    assert parse_people(LISTING) == NAMES


def test_people_who_share_a_name_keep_their_code():
    text = 'P1  Alex  labels: "a"\nP2  alex  labels: "b"\nP3  Kai  labels: "c"\n'
    assert parse_people(text) == {"P1": "Alex (P1)", "P2": "alex (P2)", "P3": "Kai"}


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


@pytest.mark.parametrize("extra", [(), ("--people", "Workspace_'demo'_has_no_people_yet."), ("--exit",)])
def test_unreadable_names_are_one_fixed_error(extra):
    with pytest.raises(NamesError, match="shows codes"):
        read_names(server_command(stub_command(*extra)), "demo", "x.db")


def test_a_missing_command_is_the_same_error():
    with pytest.raises(NamesError, match="shows codes"):
        read_names(server_command("no-such-huddlefield"), "demo", None)
