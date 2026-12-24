import json

import pytest
from claude_agent_sdk import AssistantMessage, ResultMessage, TextBlock, ToolResultBlock, ToolUseBlock, UserMessage

from huddlefield_assistant.recording import TAG, RecordingError, check_clean, dump, load, replay


def messages():
    return [
        AssistantMessage(
            content=[ToolUseBlock(id="t1", name="Agent", input={"subagent_type": "researcher", "prompt": "p"})],
            model="sonnet",
        ),
        UserMessage(
            content=[ToolResultBlock(tool_use_id="t1", content=[{"type": "text", "text": "summary"}])],
            parent_tool_use_id=None,
        ),
        AssistantMessage(content=[TextBlock(text="draft")], model="sonnet", parent_tool_use_id="t1"),
        ResultMessage(
            subtype="success",
            duration_ms=1,
            duration_api_ms=1,
            is_error=False,
            num_turns=2,
            session_id="s",
            total_cost_usd=0.01,
            usage={"input_tokens": 3},
            result="draft",
        ),
    ]


def test_round_trip_through_json_is_equal():
    data = json.loads(json.dumps(dump(messages())))
    assert load(data) == messages()


def test_plain_dicts_stay_plain():
    data = dump(messages())
    assert data[1]["content"][0]["content"] == [{"type": "text", "text": "summary"}]
    assert data[0][TAG] == "AssistantMessage"


async def test_replay_yields_the_messages_in_order():
    assert [message async for message in replay(messages())] == messages()


@pytest.mark.parametrize("tag", ["os.system", "ClaudeAgentOptions", "AgentDefinition", "HookMatcher", [], None])
def test_unknown_or_non_message_type_is_refused(tag):
    with pytest.raises(RecordingError):
        load([{TAG: tag}])


@pytest.mark.parametrize(
    "text", ["P1 and Dana spoke", "Lee withdrew", "model claude-sonnet-5-5-20261101", "{'model': 'claude-sonnet-5-5'}"]
)
def test_names_and_model_ids_anywhere_are_refused(text):
    with pytest.raises(RecordingError):
        check_clean(text, ["claude-sonnet-5-5"])


def test_pseudonyms_and_model_names_are_clean():
    check_clean("P1, anon-1 and Sample text on sonnet", ["claude-sonnet-5-5"])


@pytest.mark.parametrize("value", [object(), {TAG: "x"}, b"bytes", ("tuple",)])
def test_unrecordable_value_is_refused(value):
    with pytest.raises(RecordingError):
        dump([value])
