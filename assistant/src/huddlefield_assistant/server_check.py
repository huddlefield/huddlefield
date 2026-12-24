"""Startup check, before any model call: the server must offer exactly the expected tools.

A new tool on the server (a paid `run_lens`, say) makes the assistant refuse to start until the allowlist and
ADR 0013 change together. Free: it only lists tools.
"""

import os

from mcp import Client, StdioServerParameters

from .options import SERVER_ENV, ServerCommand
from .policy import SERVER_TOOLS


class ServerCheckError(Exception):
    """The server couldn't be reached, or its tools aren't the expected set. Messages are fixed."""


async def list_server_tools(server: StdioServerParameters, *, read_timeout: float = 60.0) -> set[str]:
    names: set[str] = set()
    async with Client(server, read_timeout_seconds=read_timeout) as client:
        cursor: str | None = None
        seen: set[str] = set()
        while True:
            page = await client.list_tools(cursor=cursor)
            names.update(tool.name for tool in page.tools)
            cursor = page.next_cursor
            if not cursor:
                return names
            if cursor in seen:
                raise RuntimeError("The server repeated a page cursor.")
            seen.add(cursor)


async def check_server(command: ServerCommand, team: str, db: str | None, *, read_timeout: float = 60.0) -> None:
    # The environment the server gets in a run (mcp's default passes only a few variables), without the keys: the
    # server never calls a model, so it never needs one (SERVER_ENV).
    env = {**os.environ, **SERVER_ENV}
    params = StdioServerParameters(command=command.command, args=command.args(team, db), env=env)
    try:
        offered = await list_server_tools(params, read_timeout=read_timeout)
    except Exception as error:  # noqa: BLE001 - any failure to reach the server is the same fixed error
        raise ServerCheckError("The Huddlefield MCP server could not be started or listed.") from error

    if offered - SERVER_TOOLS:
        raise ServerCheckError(
            "The Huddlefield MCP server offers a tool this assistant doesn't allow; update both first."
        )
    if SERVER_TOOLS - offered:
        raise ServerCheckError("The Huddlefield MCP server is missing a tool this assistant expects.")
