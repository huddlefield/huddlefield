"""The live try-out (M6 Step 7), replayed: one coordinator, a researcher with the four tools, a writer with none."""

import json
import re
from functools import cache
from pathlib import Path

import pytest
from claude_agent_sdk import AssistantMessage, ResultError, ResultMessage, ToolUseBlock
from support import REPO_MODELS, stub_command

import huddlefield_assistant.__main__ as assistant
from huddlefield_assistant.__main__ import main
from huddlefield_assistant.options import API_KEY_VARIABLE
from huddlefield_assistant.policy import RESEARCHER, SERVER_TOOLS, SPAWN_TOOL, WRITER, decide
from huddlefield_assistant.recording import check_clean, load, replay

RECORDING = Path(__file__).with_name("recordings") / "debrief.json"


@cache
def messages():
    return tuple(load(json.loads(RECORDING.read_text(encoding="utf-8"))))


@cache
def tool_calls():
    return [
        (message.parent_tool_use_id, block)
        for message in messages()
        if isinstance(message, AssistantMessage)
        for block in message.content
        if isinstance(block, ToolUseBlock)
    ]


def spawns():
    return {block.id: block.input["subagent_type"] for parent, block in tool_calls() if parent is None}


def test_coordinator_starts_the_researcher_then_the_writer_and_nothing_else():
    main_calls = [block for parent, block in tool_calls() if parent is None]
    assert [block.name for block in main_calls] == [SPAWN_TOOL, SPAWN_TOOL]
    assert [block.input["subagent_type"] for block in main_calls] == [RESEARCHER, WRITER]


def test_only_the_researcher_called_tools_and_only_server_tools():
    agents = spawns()
    inner = [(agents.get(parent), block.name) for parent, block in tool_calls() if parent is not None]
    assert inner, "the researcher made no tool calls"
    assert {agent for agent, _ in inner} == {RESEARCHER}
    assert {name for _, name in inner} <= {f"mcp__huddlefield__{tool}" for tool in SERVER_TOOLS}


def test_the_policy_allows_every_recorded_call():
    agents = spawns()
    for parent, block in tool_calls():
        agent_type = None if parent is None else agents[parent]
        assert decide(block.name, block.input, None if parent is None else "a", agent_type)


def test_the_run_finished_without_denials_inside_the_cap():
    result = messages()[-1]
    assert isinstance(result, ResultMessage)
    assert not result.is_error and result.result
    assert result.permission_denials == []
    assert 0 < result.total_cost_usd < 1.00


def test_recording_holds_no_name_and_no_model_id():
    text = RECORDING.read_text(encoding="utf-8")
    ids = [model["id"] for model in json.loads(Path(REPO_MODELS).read_text(encoding="utf-8"))["models"]]
    check_clean(text, ids)  # the same check scripts/record_run.py runs before saving


def run_replayed(monkeypatch, capsys, *flags, people=()):
    monkeypatch.setenv(API_KEY_VARIABLE, "test-key")
    recorded = list(messages())

    def replay_query(**kwargs):
        assert set(kwargs) == {"prompt", "options"}
        assert kwargs["prompt"] == "Q?"
        return replay(recorded)

    server = stub_command("--no-key", "--tools", ",".join(SERVER_TOOLS), *people)
    code = main(["--team", "tryout", "--models", REPO_MODELS, "--huddlefield", server, *flags, "Q?"], replay_query)
    out, err = capsys.readouterr()
    assert code == 0
    assert "Cost: $" in err
    return out.strip(), err, recorded[-1].result.strip()


PEOPLE = ("--people", 'P1__Zoë_Łuk__labels:_"Zoë"/P2__Sam_Ortiz__labels:_"Sam"/')


def test_replayed_run_prints_the_draft_with_names_and_the_cost(monkeypatch, capsys):
    out, err, draft = run_replayed(monkeypatch, capsys, people=PEOPLE)
    assert re.search(r"\bP1\b", draft)
    assert out == re.sub(r"\bP2\b", "Sam Ortiz", re.sub(r"\bP1\b", "Zoë Łuk", draft))
    assert "could not be read" not in err


def test_codes_prints_the_draft_unchanged(monkeypatch, capsys):
    out, err, draft = run_replayed(monkeypatch, capsys, "--codes", people=PEOPLE)
    assert out == draft
    assert "could not be read" not in err


def test_a_paid_answer_is_still_printed_when_the_names_cannot_be_read(monkeypatch, capsys):
    out, err, draft = run_replayed(monkeypatch, capsys)
    assert out == draft
    assert "shows codes" in err


def test_names_are_read_only_after_the_run_has_ended(monkeypatch, capsys):
    events = []

    async def query_fn(**_):
        for message in messages():
            yield message
        events.append("run ended")

    def read(*_):
        events.append("names read")
        return {}

    monkeypatch.setenv(API_KEY_VARIABLE, "test-key")
    monkeypatch.setattr(assistant, "read_names", read)
    server = stub_command("--tools", ",".join(SERVER_TOOLS))
    assert main(["--team", "tryout", "--models", REPO_MODELS, "--huddlefield", server, "Q?"], query_fn) == 0
    assert events == ["run ended", "names read"]


@pytest.mark.parametrize(
    ("status", "expected"), [(401, "didn't accept the API key"), (529, "failed before it finished")]
)
def test_a_failed_run_says_when_the_key_was_rejected_and_never_echoes_the_error(monkeypatch, capsys, status, expected):
    async def query_fn(**_):
        raise ResultError("secret detail", data={"api_error_status": status, "result": "secret detail"})
        yield

    monkeypatch.setenv(API_KEY_VARIABLE, "test-key")
    server = stub_command("--tools", ",".join(SERVER_TOOLS))
    assert main(["--team", "tryout", "--models", REPO_MODELS, "--huddlefield", server, "Q?"], query_fn) == 1
    err = capsys.readouterr().err
    assert expected in err
    assert "secret detail" not in err
