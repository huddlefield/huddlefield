"""The tool boundary: which calls the assistant's models may make (ADR 0013, architecture.md "Session assistant").

The coordinator (main thread) may only start the two named subagents. The researcher may call only the four
read-only Huddlefield MCP tools; the writer may call nothing. Every other call is denied in code, so no tool can return
transcript text, a file or a name. There is no text opt-in: the store keeps no text, and one needs an ADR amendment.
"""

from typing import Any

SERVER_NAME = "huddlefield"
"""Matches `HuddlefieldServer.Name` in src/Huddlefield.Mcp, so the SDK names the tools `mcp__huddlefield__<tool>`."""

SERVER_TOOLS = frozenset({"list_sessions", "get_session_metrics", "get_findings", "compare_sessions"})
"""The tools `huddlefield mcp` must offer, no more and no fewer (checked at startup by `server_check`)."""

RESEARCHER_TOOLS = frozenset(f"mcp__{SERVER_NAME}__{name}" for name in SERVER_TOOLS)
"""The fully qualified names the researcher may call."""

SPAWN_TOOL = "Agent"
"""The built-in tool that starts a subagent; its input names the subagent in `subagent_type`."""

RESEARCHER = "researcher"
WRITER = "writer"
SUBAGENTS = frozenset({RESEARCHER, WRITER})

ALLOWED_TOOLS = frozenset({SPAWN_TOOL, *RESEARCHER_TOOLS})
"""Every tool name pre-approved for the run; the hook narrows it per agent."""

DENY_REASON = "Only the Huddlefield session tools are available to this assistant."
"""Fixed: a denial never echoes the tool name or its input."""


def decide(tool_name: object, tool_input: object, agent_id: object, agent_type: object) -> bool:
    """True only for a call this agent may make; exact, case-sensitive matches throughout.

    The SDK sets `agent_id` and `agent_type` together inside a subagent and leaves both out on the main thread.
    """
    if agent_id is None and agent_type is None:
        return tool_name == SPAWN_TOOL and _plain_spawn(tool_input)
    if isinstance(agent_id, str) and agent_type == RESEARCHER:
        return isinstance(tool_name, str) and tool_name in RESEARCHER_TOOLS
    return False


SPAWN_KEYS = frozenset({"description", "prompt", "subagent_type", "run_in_background"})
"""The only `Agent` input keys allowed. The tool also takes `model`, `effort`, `cwd` and `isolation` (a worktree or a
remote cloud run); any of those would override the agent definition or move the run, so it is denied."""


def _plain_spawn(tool_input: object) -> bool:
    """A foreground start of a named subagent with a text task and nothing else."""
    return (
        isinstance(tool_input, dict)
        and set(tool_input) <= SPAWN_KEYS
        and isinstance(tool_input.get("subagent_type"), str)
        and tool_input["subagent_type"] in SUBAGENTS
        and isinstance(tool_input.get("prompt"), str)
        and isinstance(tool_input.get("description", ""), str)
        and tool_input.get("run_in_background", False) is False
    )


async def pre_tool_use(input_data: dict[str, Any], tool_use_id: str | None, context: Any) -> dict[str, Any]:
    """`PreToolUse` hook: allow a call the calling agent may make, deny everything else with a fixed reason."""
    allowed = decide(
        input_data.get("tool_name"),
        input_data.get("tool_input"),
        input_data.get("agent_id"),
        input_data.get("agent_type"),
    )
    output: dict[str, Any] = {"hookEventName": "PreToolUse", "permissionDecision": "allow" if allowed else "deny"}
    if not allowed:
        output["permissionDecisionReason"] = DENY_REASON
    return {"hookSpecificOutput": output}
