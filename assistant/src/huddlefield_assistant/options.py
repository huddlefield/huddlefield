"""Agent SDK options with every layer of the tool boundary set (architecture.md "Session assistant")."""

from collections.abc import Mapping
from dataclasses import dataclass

from claude_agent_sdk import ClaudeAgentOptions, HookMatcher

from .agents import AGENTS, RULES
from .policy import ALLOWED_TOOLS, SERVER_NAME, SPAWN_TOOL, pre_tool_use

API_KEY_VARIABLE = "HUDDLEFIELD_ANTHROPIC_API_KEY"
"""The app's key, kept apart from ANTHROPIC_API_KEY so Claude Code stays on the subscription (CLAUDE.md)."""

SYSTEM_PROMPT = f"""You coordinate a coach's question about their team's stored meetings. The user is the coach.
You have no Huddlefield tools yourself. First start the researcher with the coach's question as its task. Then start the
writer with the researcher's whole summary and the question. Answer with the writer's draft unchanged.
{RULES}
If the coach names someone, ask for the pseudonym, which they can look up with `huddlefield people list`, and don't
start a subagent. A question can come with earlier exchanges from the same conversation. Use them only to understand
what it refers to, give each subagent a task that makes sense without them, and have the researcher fetch every number
again. An anon label belongs to one meeting in one answer: never treat it as the same person in another. Don't suggest
remedies about a person; `huddlefield analyze` does that with its own checks."""


MAX_TURNS = 20
MAX_BUDGET_USD = 1.00
"""Caps on one question (one paid run); the SDK stops the run at either."""

CLEARED_VARIABLES = (
    API_KEY_VARIABLE,
    "ANTHROPIC_AUTH_TOKEN",
    "ANTHROPIC_BASE_URL",
    "CLAUDE_CODE_OAUTH_TOKEN",
    "CLAUDE_CODE_USE_BEDROCK",
    "CLAUDE_CODE_USE_VERTEX",
    "CLAUDE_CODE_USE_FOUNDRY",
)
"""Set to "" for the SDK's subprocess, which merges `env` over the inherited environment: another login, endpoint or
provider in the coach's shell can't take over from the Huddlefield key. The SDK's CLI gets the key as ANTHROPIC_API_KEY;
the Huddlefield server doesn't get it under either name (SERVER_ENV)."""

SERVER_ENV = dict.fromkeys((*CLEARED_VARIABLES, "ANTHROPIC_API_KEY"), "")
"""The Huddlefield MCP server's own `env`, merged over what it inherits (from the SDK's CLI in a run, from this process
in the startup check): it never calls a model, so it gets no key, token, endpoint or provider switch (M6 close)."""

DISABLED_FEATURES = ("CLAUDE_CODE_DISABLE_AUTO_MEMORY", "CLAUDE_CODE_DISABLE_CLAUDE_MDS")
"""Set to "1": the coach's own Claude Code memory and CLAUDE.md files for the folder never reach the run's context
(`setting_sources=[]` alone leaves auto memory on)."""

NO_TRANSCRIPT_VARIABLE = "CLAUDE_CODE_SKIP_PROMPT_HISTORY"
"""Set to "1": the SDK's CLI doesn't save the run's transcript under the coach's Claude folder, where it would outlive a
withdrawn consent (the Python SDK has no option for it)."""

CONNECTORS_VARIABLE = "ENABLE_CLAUDEAI_MCP_SERVERS"
"""Set to "false": the coach's claude.ai connectors are never loaded (`strict_mcp_config` keeps them out too), and the
SDK's CLI doesn't print its notice that the API key disables them."""


@dataclass(frozen=True)
class ServerCommand:
    """How to start the Huddlefield CLI: the executable and any arguments before `mcp`, `people` or `consent`."""

    command: str = "huddlefield"
    prefix: tuple[str, ...] = ()

    def args(self, team: str, db: str | None) -> list[str]:
        return self._with_store(["mcp"], team, db)

    def people_args(self, team: str, db: str | None) -> list[str]:
        """`people list` for the same workspace and store: who each pseudonym is, for the coach's screen only."""
        return self._with_store(["people", "list"], team, db)

    def consent_args(self, team: str, db: str | None) -> list[str]:
        """`consent list` likewise: compared between questions, never shown or sent."""
        return self._with_store(["consent", "list"], team, db)

    def _with_store(self, verb: list[str], team: str, db: str | None) -> list[str]:
        store = [] if db is None else ["--db", db]
        return [*self.prefix, *verb, "--team", team, *store]


class MissingApiKeyError(Exception):
    """HUDDLEFIELD_ANTHROPIC_API_KEY isn't set."""


def build_options(
    *, team: str, db: str | None, server: ServerCommand, model: str, environ: Mapping[str, str]
) -> ClaudeAgentOptions:
    key = environ.get(API_KEY_VARIABLE)
    if not key:
        raise MissingApiKeyError(f"Set {API_KEY_VARIABLE} first.")

    return ClaudeAgentOptions(
        # Layer 1: no built-in tools but the one that starts the two named subagents (no files, shell or web).
        tools=[SPAWN_TOOL],
        agents=AGENTS,
        # Layer 2: only this server; ignore .mcp.json, user MCP config, settings, hooks and CLAUDE.md.
        mcp_servers={
            SERVER_NAME: {"type": "stdio", "command": server.command, "args": server.args(team, db), "env": SERVER_ENV},
        },
        strict_mcp_config=True,
        setting_sources=[],
        # Layer 3: pre-approve only the spawn tool and the Huddlefield tools; anything else is denied without a prompt.
        allowed_tools=sorted(ALLOWED_TOOLS),
        permission_mode="dontAsk",
        # Layer 4: the rule in code, per agent (policy.decide). A failing hook blocks the call instead of allowing it.
        hooks={"PreToolUse": [HookMatcher(matcher=None, hooks=[pre_tool_use], on_failure="block")]},
        system_prompt=SYSTEM_PROMPT,
        model=model,
        max_turns=MAX_TURNS,
        max_budget_usd=MAX_BUDGET_USD,
        env={
            **dict.fromkeys(CLEARED_VARIABLES, ""),
            **dict.fromkeys(DISABLED_FEATURES, "1"),
            NO_TRANSCRIPT_VARIABLE: "1",
            CONNECTORS_VARIABLE: "false",
            "ANTHROPIC_API_KEY": key,
        },
    )
