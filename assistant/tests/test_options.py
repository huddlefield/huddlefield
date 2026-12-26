import pytest

from huddlefield_assistant.agents import AGENTS
from huddlefield_assistant.options import (
    API_KEY_VARIABLE,
    CLEARED_VARIABLES,
    MAX_BUDGET_USD,
    MAX_TURNS,
    SERVER_ENV,
    SYSTEM_PROMPT,
    MissingApiKeyError,
    ServerCommand,
    build_options,
)
from huddlefield_assistant.policy import (
    ALLOWED_TOOLS,
    RESEARCHER,
    RESEARCHER_TOOLS,
    SPAWN_TOOL,
    SUBAGENTS,
    WRITER,
    pre_tool_use,
)

ENV = {API_KEY_VARIABLE: "test-key"}
DEFAULT_SERVER = ServerCommand()


def build(db=None, server=DEFAULT_SERVER, environ=ENV):
    return build_options(team="tryout", db=db, server=server, model="model-id", environ=environ)


def test_only_the_spawn_tool_is_built_in():
    assert build().tools == [SPAWN_TOOL]


def test_two_subagents_with_their_own_tools_and_the_coaches_model():
    agents = build().agents
    assert agents == AGENTS
    assert set(agents) == SUBAGENTS
    assert set(agents[RESEARCHER].tools) == RESEARCHER_TOOLS
    assert agents[WRITER].tools == []
    assert set(agents[WRITER].disallowedTools) == ALLOWED_TOOLS
    assert agents[RESEARCHER].disallowedTools == [SPAWN_TOOL]
    for agent in agents.values():
        assert agent.model == "inherit"
        assert 0 < agent.maxTurns < MAX_TURNS
        unset = (agent.mcpServers, agent.skills, agent.memory, agent.initialPrompt, agent.background, agent.effort)
        assert all(value is None for value in unset) and agent.permissionMode is None


def test_prompts_hold_no_model_id():
    texts = [SYSTEM_PROMPT, *(agent.prompt for agent in AGENTS.values())]
    assert not any("claude-" in text for text in texts)


@pytest.mark.parametrize("prompt", [SYSTEM_PROMPT, *(agent.prompt for agent in AGENTS.values())])
def test_every_prompt_keeps_the_pseudonym_consent_and_behaviour_rules(prompt):
    assert "never use, ask for or guess" in prompt
    assert "never infer what was" in prompt
    assert "never personality or diagnoses" in prompt


def test_only_the_huddlefield_server_and_no_settings_loaded():
    options = build()
    assert list(options.mcp_servers) == ["huddlefield"]
    assert options.strict_mcp_config is True
    assert options.setting_sources == []


def test_only_allowed_tools_pre_approved_and_nothing_prompts():
    options = build()
    assert set(options.allowed_tools) == ALLOWED_TOOLS
    assert options.permission_mode == "dontAsk"
    assert not options.disallowed_tools or set(options.disallowed_tools).isdisjoint(ALLOWED_TOOLS)
    assert options.can_use_tool is None


def test_pre_tool_use_hook_matches_every_tool_and_fails_closed():
    matchers = build().hooks["PreToolUse"]
    assert len(matchers) == 1
    assert matchers[0].matcher is None
    assert matchers[0].hooks == [pre_tool_use]
    assert matchers[0].on_failure == "block"
    assert set(build().hooks) == {"PreToolUse"}


def test_server_args_without_db():
    server = build().mcp_servers["huddlefield"]
    assert server == {
        "type": "stdio",
        "command": "huddlefield",
        "args": ["mcp", "--team", "tryout"],
        "env": SERVER_ENV,
    }


@pytest.mark.parametrize("name", [*CLEARED_VARIABLES, "ANTHROPIC_API_KEY"])
def test_the_server_gets_no_key_token_or_endpoint(name):
    assert build().mcp_servers["huddlefield"]["env"][name] == ""


def test_server_args_with_db_and_prefix():
    prefix = ("run", "--project", "src/Huddlefield.Cli", "--no-build", "--")
    server = build(db=".huddlefield/tryout.db", server=ServerCommand("dotnet", prefix)).mcp_servers["huddlefield"]
    assert server["command"] == "dotnet"
    assert server["args"] == [*prefix, "mcp", "--team", "tryout", "--db", ".huddlefield/tryout.db"]


def test_names_are_read_from_the_same_workspace_and_store():
    server = ServerCommand("dotnet", ("run", "--"))
    assert server.people_args("tryout", "x.db") == ["run", "--", "people", "list", "--team", "tryout", "--db", "x.db"]
    assert server.people_args("tryout", None) == ["run", "--", "people", "list", "--team", "tryout"]
    assert server.consent_args("tryout", "x.db") == ["run", "--", "consent", "list", "--team", "tryout", "--db", "x.db"]


def test_api_key_comes_from_the_huddlefield_variable_only():
    env = build(environ={**ENV, "ANTHROPIC_API_KEY": "claude-code-key"}).env
    assert env["ANTHROPIC_API_KEY"] == "test-key"


@pytest.mark.parametrize(
    "name", [API_KEY_VARIABLE, "ANTHROPIC_AUTH_TOKEN", "ANTHROPIC_BASE_URL", "CLAUDE_CODE_OAUTH_TOKEN"]
)
def test_other_logins_endpoints_and_the_key_name_are_cleared(name):
    assert build().env[name] == ""


@pytest.mark.parametrize("name", ["CLAUDE_CODE_DISABLE_AUTO_MEMORY", "CLAUDE_CODE_DISABLE_CLAUDE_MDS"])
def test_local_memory_and_claude_md_are_off(name):
    assert build().env[name] == "1"


def test_no_transcript_is_saved_on_the_coachs_machine():
    assert build().env["CLAUDE_CODE_SKIP_PROMPT_HISTORY"] == "1"


def test_the_coordinator_never_links_anon_labels_or_reuses_old_numbers():
    text = " ".join(SYSTEM_PROMPT.split())
    assert "never treat it as the same person in another" in text
    assert "fetch every number again" in text


def test_claude_ai_connectors_are_off():
    assert build().env["ENABLE_CLAUDEAI_MCP_SERVERS"] == "false"


def test_a_question_has_turn_and_cost_caps():
    options = build()
    assert options.max_turns == MAX_TURNS > 0
    assert options.max_budget_usd == MAX_BUDGET_USD > 0


@pytest.mark.parametrize("environ", [{}, {API_KEY_VARIABLE: ""}, {"ANTHROPIC_API_KEY": "claude-code-key"}])
def test_missing_huddlefield_key_stops_before_anything_runs(environ):
    with pytest.raises(MissingApiKeyError):
        build(environ=environ)
