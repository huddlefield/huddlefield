import pytest

from huddlefield_assistant.policy import (
    DENY_REASON,
    RESEARCHER,
    RESEARCHER_TOOLS,
    SPAWN_TOOL,
    SUBAGENTS,
    WRITER,
    decide,
    pre_tool_use,
)

SERVER_TOOL_NAMES = [
    "mcp__huddlefield__list_sessions",
    "mcp__huddlefield__get_session_metrics",
    "mcp__huddlefield__get_findings",
    "mcp__huddlefield__compare_sessions",
]

NEVER_ALLOWED = [
    "Bash",
    "Read",
    "Write",
    "Edit",
    "Glob",
    "Grep",
    "WebFetch",
    "WebSearch",
    "Task",
    "ListMcpResourcesTool",
    "ReadMcpResourceTool",
    "mcp__huddlefield__run_lens",
    "mcp__other__list_sessions",
    "MCP__HUDDLEFIELD__LIST_SESSIONS",
    "mcp__huddlefield__list_sessions ",
    "mcp__huddlefield__",
    "",
    None,
    42,
]

MAIN = {}
IN_RESEARCHER = {"agent_id": "a1", "agent_type": RESEARCHER}
IN_WRITER = {"agent_id": "a2", "agent_type": WRITER}


def hook_input(tool_name, tool_input=None, where=MAIN):
    return {"tool_name": tool_name, "tool_input": {} if tool_input is None else tool_input, **where}


async def decision(data):
    return (await pre_tool_use(data, "id", None))["hookSpecificOutput"]["permissionDecision"]


def spawn(subagent_type):
    return {"description": "d", "prompt": "p", "subagent_type": subagent_type}


def test_names():
    assert SPAWN_TOOL == "Agent"
    assert SUBAGENTS == frozenset({RESEARCHER, WRITER}) == frozenset({"researcher", "writer"})
    assert RESEARCHER_TOOLS == frozenset(SERVER_TOOL_NAMES)


@pytest.mark.parametrize("subagent_type", [RESEARCHER, WRITER])
async def test_main_thread_may_start_the_two_subagents(subagent_type):
    assert await decision(hook_input("Agent", spawn(subagent_type))) == "allow"
    in_foreground = {**spawn(subagent_type), "run_in_background": False}
    assert await decision(hook_input("Agent", in_foreground)) == "allow"
    assert await decision(hook_input("Agent", {"subagent_type": subagent_type, "prompt": "p"})) == "allow"


@pytest.mark.parametrize(
    "tool_input",
    [
        spawn("general-purpose"),
        spawn("Researcher"),
        spawn("researcher "),
        spawn(None),
        spawn(["researcher"]),
        {"description": "d", "prompt": "p"},
        {"subagent_type": "researcher", "description": "d"},
        {**spawn(RESEARCHER), "prompt": None},
        {**spawn(RESEARCHER), "description": 3},
        {**spawn(RESEARCHER), "run_in_background": True},
        {**spawn(RESEARCHER), "run_in_background": "false"},
        {**spawn(RESEARCHER), "model": "opus"},
        {**spawn(RESEARCHER), "effort": "max"},
        {**spawn(RESEARCHER), "isolation": "remote"},
        {**spawn(WRITER), "cwd": "C:/"},
        {},
        "researcher",
        None,
    ],
)
async def test_main_thread_may_not_start_anything_else(tool_input):
    assert await decision({"tool_name": "Agent", "tool_input": tool_input}) == "deny"


@pytest.mark.parametrize("name", SERVER_TOOL_NAMES + NEVER_ALLOWED)
async def test_main_thread_may_not_call_tools_itself(name):
    assert await decision(hook_input(name)) == "deny"


@pytest.mark.parametrize("name", SERVER_TOOL_NAMES)
async def test_researcher_may_call_the_server_tools(name):
    assert await decision(hook_input(name, where=IN_RESEARCHER)) == "allow"


@pytest.mark.parametrize("name", ["Agent", *NEVER_ALLOWED])
async def test_researcher_may_call_nothing_else(name):
    assert await decision(hook_input(name, spawn(WRITER), where=IN_RESEARCHER)) == "deny"


@pytest.mark.parametrize("name", ["Agent", *SERVER_TOOL_NAMES, *NEVER_ALLOWED])
async def test_writer_may_call_nothing(name):
    assert await decision(hook_input(name, spawn(RESEARCHER), where=IN_WRITER)) == "deny"


@pytest.mark.parametrize(
    "where",
    [
        {"agent_id": "a3", "agent_type": "general-purpose"},
        {"agent_id": "a3", "agent_type": None},
        {"agent_id": "a3"},
        {"agent_type": RESEARCHER},
        {"agent_id": None, "agent_type": RESEARCHER},
        {"agent_id": 7, "agent_type": RESEARCHER},
    ],
)
async def test_unknown_or_partial_agent_context_is_denied(where):
    assert await decision(hook_input("mcp__huddlefield__list_sessions", where=where)) == "deny"
    assert await decision(hook_input("Agent", spawn(RESEARCHER), where=where)) == "deny"


@pytest.mark.parametrize("name", NEVER_ALLOWED)
def test_decide_matches_the_hook(name):
    assert not decide(name, {}, None, None)
    assert not decide(name, {}, "a1", RESEARCHER)


async def test_missing_tool_name_is_denied():
    assert await decision({}) == "deny"


async def test_deny_reason_is_fixed_and_never_echoes_the_call():
    secret = "Alice Example transcript.vtt"
    result = await pre_tool_use(hook_input(f"Read {secret}", {"file_path": secret}), "id", None)
    output = result["hookSpecificOutput"]
    assert output["hookEventName"] == "PreToolUse"
    assert output["permissionDecisionReason"] == DENY_REASON
    assert secret not in repr(result)
