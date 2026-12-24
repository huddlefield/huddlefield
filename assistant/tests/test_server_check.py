import sys
from pathlib import Path

import pytest

from huddlefield_assistant.options import API_KEY_VARIABLE, ServerCommand
from huddlefield_assistant.policy import SERVER_TOOLS
from huddlefield_assistant.server_check import ServerCheckError, check_server

STUB = str(Path(__file__).with_name("stub_server.py"))


def stub(*extra: str) -> ServerCommand:
    return ServerCommand(sys.executable, ("-I", STUB, *extra))


def tools(*names: str) -> tuple[str, ...]:
    return ("--tools", ",".join(names))


async def test_exact_tool_set_passes():
    await check_server(stub(*tools(*SERVER_TOOLS)), "tryout", None, read_timeout=30)


async def test_team_and_db_reach_the_server_command():
    expect = ("--expect", "mcp --team tryout --db .huddlefield/tryout.db")
    await check_server(stub(*tools(*SERVER_TOOLS), *expect), "tryout", ".huddlefield/tryout.db", read_timeout=30)


async def test_no_api_key_reaches_the_server(monkeypatch):
    monkeypatch.setenv(API_KEY_VARIABLE, "test-key")
    monkeypatch.setenv("ANTHROPIC_API_KEY", "other-key")
    await check_server(stub(*tools(*SERVER_TOOLS), "--no-key"), "tryout", None, read_timeout=30)


async def test_the_key_check_is_checked(monkeypatch):
    monkeypatch.setattr("huddlefield_assistant.server_check.SERVER_ENV", {})
    monkeypatch.setenv(API_KEY_VARIABLE, "test-key")
    with pytest.raises(ServerCheckError, match="could not be started"):
        await check_server(stub(*tools(*SERVER_TOOLS), "--no-key"), "tryout", None, read_timeout=30)


async def test_the_expectation_is_checked():
    expect = ("--expect", "mcp --team tryout --db other.db")
    with pytest.raises(ServerCheckError, match="could not be started"):
        await check_server(stub(*tools(*SERVER_TOOLS), *expect), "tryout", ".huddlefield/tryout.db", read_timeout=30)


async def test_extra_tool_refuses_to_start():
    with pytest.raises(ServerCheckError, match="doesn't allow"):
        await check_server(stub(*tools(*SERVER_TOOLS, "run_lens")), "tryout", None, read_timeout=30)


async def test_missing_tool_refuses_to_start():
    with pytest.raises(ServerCheckError, match="missing"):
        await check_server(stub(*tools("list_sessions")), "tryout", None, read_timeout=30)


async def test_unreachable_server_gets_a_fixed_error():
    with pytest.raises(ServerCheckError, match="could not be started") as caught:
        await check_server(stub("--exit"), "Alice Example", None, read_timeout=30)
    assert "Alice" not in str(caught.value)


async def test_missing_command_gets_a_fixed_error():
    with pytest.raises(ServerCheckError, match="could not be started"):
        await check_server(ServerCommand("huddlefield-does-not-exist"), "tryout", None, read_timeout=30)
