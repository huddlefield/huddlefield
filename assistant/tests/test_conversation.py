"""The talk loop: what is asked, what is sent, and what is forgotten. No model and no CLI."""

import pytest
from claude_agent_sdk import ResultError, ResultMessage
from support import REPO_MODELS

import huddlefield_assistant.__main__ as assistant
from huddlefield_assistant.conversation import MAX_HISTORY_CHARS, Conversation
from huddlefield_assistant.names import NamesError, People, parse_people
from huddlefield_assistant.options import API_KEY_VARIABLE

LISTING = 'P1  Dana Lee  labels: "Dana Lee", "Dee"\nP2  Sam Ortiz  labels: "Sam Ortiz"\n'


def team(state="same", listing=LISTING):
    return People(*parse_people(listing), state)


def answer(text, cost=0.05):
    return ResultMessage(
        subtype="success",
        duration_ms=1,
        duration_api_ms=1,
        is_error=False,
        num_turns=1,
        session_id="s",
        total_cost_usd=cost,
        result=text,
    )


class Talk:
    """Runs `main` with scripted typing, answers and people; keeps everything handed to the SDK."""

    def __init__(self, monkeypatch, capsys):
        self.sent = []
        self.options = []
        self.events = []
        self.monkeypatch = monkeypatch
        self.capsys = capsys

    def run(self, question, typed=(), answers=(), people=None, flags=(), tty=True):
        lines, replies, states = iter(typed), iter(answers), iter(people or [])

        async def no_check(*_):
            return None

        def read_line(*_):
            self.events.append("read")
            try:
                return next(lines)
            except StopIteration:
                raise EOFError from None

        def read_people(*_):
            state = next(states, None) if people else team()
            if state is None:
                raise NamesError("The names could not be read.")
            return state

        async def query_fn(**kwargs):
            self.sent.append(kwargs["prompt"])
            self.options.append(kwargs["options"])
            reply = next(replies)
            if isinstance(reply, Exception):
                raise reply
            yield reply

        self.monkeypatch.setenv(API_KEY_VARIABLE, "test-key")
        self.monkeypatch.setattr(assistant, "check_server", no_check)
        self.monkeypatch.setattr(assistant, "read_people", read_people)
        self.monkeypatch.setattr("builtins.input", read_line)
        self.monkeypatch.setattr(assistant, "_discard_typed", lambda: self.events.append("discard"))
        self.monkeypatch.setattr("sys.stdin.isatty", lambda: tty, raising=False)
        code = assistant.main(["--team", "t", "--models", REPO_MODELS, *flags, question], query_fn)
        out, err = self.capsys.readouterr()
        return code, out, err


@pytest.fixture
def talk(monkeypatch, capsys):
    return Talk(monkeypatch, capsys)


def test_a_follow_up_carries_the_coded_conversation_and_no_name_is_ever_sent(talk):
    code, out, err = talk.run(
        "Did Dana or Sam Ortiz speak most?",
        typed=["", "How did Dee's share change?", "", ""],
        answers=[answer("P1 spoke most."), answer("P1 went up, anon-1 down.")],
    )
    assert code == 0
    assert talk.sent[0] == "Did P1 or P2 speak most?"
    assert "Coach: Did P1 or P2 speak most?\n\nYou: P1 spoke most." in talk.sent[1]
    assert talk.sent[1].endswith("The coach's question now: How did P1's share change?")
    everything = repr((talk.sent, talk.options)).casefold()
    assert not any(name in everything for name in ("dana", "dee", "ortiz"))
    assert out == "Dana Lee spoke most.\nDana Lee went up, anon-1 down.\n"
    assert "Will send: Did P1 or P2 speak most?" in err
    assert "Will send (with the last 1 coded question and answer): How did P1's share change?" in err
    assert "total so far: $0.1000" in err


def test_codes_shows_codes_but_still_sends_codes(talk):
    _, out, _ = talk.run("Did Dana talk?", typed=["", ""], answers=[answer("P1 did.")], flags=["--codes"])
    assert talk.sent == ["Did P1 talk?"]
    assert out == "P1 did.\n"


def test_what_was_typed_too_early_is_dropped_before_each_confirmation_only(talk):
    talk.run("How was Dana?", typed=["", "And Sam?", "", ""], answers=[answer("P1 led."), answer("P2 followed.")])
    assert talk.events == ["discard", "read", "read", "discard", "read", "read"]


@pytest.mark.parametrize("reply", ["n", "no", "what?"])
def test_anything_but_enter_or_yes_sends_nothing(talk, reply):
    code, out, err = talk.run("Did Danna talk?", typed=[reply, ""])
    assert (code, out, talk.sent) == (0, "", [])
    assert "Not sent." in err


def test_the_end_of_input_sends_nothing(talk):
    assert talk.run("Did Dana talk?")[0] == 0
    assert talk.sent == []


def test_an_ambiguous_name_is_not_sent_and_can_be_asked_again(talk):
    two = team(listing='P1  Dana Lee  labels: "a"\nP2  Dana Park  labels: "b"\n')
    _, _, err = talk.run(
        "How was Dana?", typed=["How was Dana Park?", "", ""], answers=[answer("Fine.")], people=[two, two]
    )
    assert '"Dana" can mean Dana Lee (P1), Dana Park (P2)' in err
    assert talk.sent == ["How was P2?"]


def test_a_change_in_consent_forgets_the_conversation(talk):
    _, _, err = talk.run(
        "How was Dana?",
        typed=["", "And Sam?", "", ""],
        answers=[answer("P1 led."), answer("P2 followed.")],
        people=[team(), team("withdrawn")],
    )
    assert talk.sent == ["How was P1?", "And P2?"]
    assert "are forgotten" in err


def test_a_change_while_waiting_for_enter_is_caught_and_asked_again(talk):
    renumbered = team("merged", 'P1  Sam Ortiz  labels: "x"\nP3  Dana Lee  labels: "y"\n')
    talk.run(
        "How was Dana?",
        typed=["", "And Sam?", "", "", ""],
        answers=[answer("P1 led."), answer("Fine.")],
        people=[team(), team(), renumbered],
    )
    assert talk.sent == ["How was P1?", "And P1?"]


def test_unreadable_names_send_nothing_and_forget_the_conversation(talk):
    _, out, err = talk.run(
        "How was P1?",
        typed=["", "And Sam?", "And Sam?", "", ""],
        answers=[answer("P1 led."), answer("P2 followed.")],
        people=[team(), None, team()],
    )
    assert talk.sent == ["How was P1?", "And P2?"]
    assert "could not be read, so nothing was sent" in err
    assert out == "Dana Lee led.\nSam Ortiz followed.\n"


def test_names_that_become_unreadable_while_waiting_for_enter_send_nothing(talk):
    talk.run("How was P1?", typed=["", "And Sam?", "", "", ""], answers=[answer("P1 led.")], people=[team(), team()])
    assert talk.sent == ["How was P1?"]


def test_a_word_that_is_also_a_name_is_pointed_out_before_enter(talk):
    mark = team(listing='P1  Mark Ng  labels: "a"\n')
    _, _, err = talk.run("how did mark do?", typed=["n"], people=[mark])
    assert err.index('ordinary word: "mark"') < err.index("Will send:")
    code, _, err = talk.run("how did mark do?", people=[mark], flags=["--yes"])
    assert (code, talk.sent) == (2, [])
    assert "Nothing was sent" in err


def test_a_failed_follow_up_keeps_the_conversation(talk):
    failed = ResultError("secret detail", data={"api_error_status": 529})
    code, _, err = talk.run(
        "How was Dana?",
        typed=["", "And Sam?", "", "And Sam now?", "", ""],
        answers=[answer("P1 led."), failed, answer("P2 followed.")],
    )
    assert code == 0
    assert "secret detail" not in err
    assert "P1 led." in talk.sent[2] and "Coach: And P2?" not in talk.sent[2]


def test_a_rejected_key_ends_the_conversation(talk):
    rejected = ResultError("x", data={"api_error_status": 401})
    code, _, err = talk.run("Q?", typed=["", "Again?", ""], answers=[rejected])
    assert (code, len(talk.sent)) == (1, 1)
    assert "didn't accept the API key" in err


def test_without_a_terminal_nothing_is_sent_unless_yes(talk):
    code, _, err = talk.run("How was Dana?", tty=False)
    assert (code, talk.sent) == (2, [])
    assert "--yes" in err


def test_yes_codes_the_question_and_stops_after_one_answer(talk):
    code, out, err = talk.run("How was Dana?", answers=[answer("P1 led.")], flags=["--yes"], tty=False)
    assert (code, talk.sent, out) == (0, ["How was P1?"], "Dana Lee led.\n")
    assert "Sending: How was P1?" in err


@pytest.mark.parametrize("people", [[None], [team(listing='P1  Dana A  labels: "a"\nP2  Dana B  labels: "b"\n')]])
def test_yes_sends_nothing_when_a_name_cannot_become_a_code(talk, people):
    code, _, err = talk.run("How was Dana?", people=people, flags=["--yes"])
    assert (code, talk.sent) == (2, [])
    assert "Nothing was sent" in err


def test_history_drops_the_oldest_first():
    talk = Conversation()
    talk.add("first", "a" * (MAX_HISTORY_CHARS - 100))
    talk.add("second", "b" * 200)
    assert len(talk) == 1
    assert "first" not in talk.prompt("now") and "second" in talk.prompt("now")
    talk.add("huge", "c" * MAX_HISTORY_CHARS)
    assert talk.prompt("now") == "now"
