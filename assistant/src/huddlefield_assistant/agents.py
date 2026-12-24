"""The two subagents the coordinator may start, each in its own context (architecture.md "Session assistant").

The researcher reads the store through the Huddlefield tools and returns a summary; the writer drafts the debrief from
that summary alone. Only the summary and the draft reach the coordinator. The hook in `policy` enforces the tools.
"""

from claude_agent_sdk import AgentDefinition

from .policy import RESEARCHER, RESEARCHER_TOOLS, SPAWN_TOOL, WRITER

RULES = """People appear as workspace pseudonyms (P1, P2) or per-result labels (anon-1); never use, ask for or guess
names. There is no transcript text. Items left out for consent are counts: report the count and never infer what was
withheld. Describe roles and behaviour, never personality or diagnoses."""

RESEARCHER_PROMPT = f"""You research a coach's stored meetings with the Huddlefield tools and report what you found.
{RULES}
Start with list_sessions, then fetch only what the task needs: get_session_metrics, get_findings, compare_sessions.
Return a plain summary for a writer who can't see the tools: session ids and dates; the numbers and codes that answer
the task, with the session id each comes from; changes between sessions; counts of withheld items. No advice."""

WRITER_PROMPT = f"""You draft a short debrief for a coach from a researcher's summary, which is all you get.
{RULES}
Use only facts in the summary, with their session ids; add none. If the summary can't answer something, say so.
Don't suggest remedies about a person; `huddlefield analyze` does that with its own checks. Plain Markdown, under 300
words."""

RESEARCHER_MAX_TURNS = 12
WRITER_MAX_TURNS = 3

AGENTS = {
    RESEARCHER: AgentDefinition(
        description="Reads the team's stored sessions, metrics and findings with the Huddlefield tools and returns a "
        "pseudonym-only summary with session ids. Use first, for every question.",
        prompt=RESEARCHER_PROMPT,
        tools=sorted(RESEARCHER_TOOLS),
        disallowedTools=[SPAWN_TOOL],
        model="inherit",
        maxTurns=RESEARCHER_MAX_TURNS,
    ),
    WRITER: AgentDefinition(
        description="Drafts the coach's debrief from the researcher's summary, which you pass in full in the prompt. "
        "Has no tools.",
        prompt=WRITER_PROMPT,
        tools=[],
        # In case the CLI ever reads an empty list as "inherit": name every tool the run has as off-limits too.
        disallowedTools=[SPAWN_TOOL, *sorted(RESEARCHER_TOOLS)],
        model="inherit",
        maxTurns=WRITER_MAX_TURNS,
    ),
}
