# 0001 — Fixed workflow for analysis, agent only for open questions

**Status:** Accepted (2026-10-10); amended by ADR 0019 (open questions also run in .NET, as `huddlefield ask`)

**Context:** Huddlefield analyzes transcripts in a known sequence: ingest, redact, compute metrics,
run lenses, validate, store, suggest, report. Results must be reproducible, auditable and cheap,
and must never send unredacted data to a model. Open-ended questions across many sessions
("how has P3's participation changed?") are the only part with no fixed path.

**Decision:** The analysis pipeline is ordinary .NET code with a fixed order. Claude is called only
for bounded judgments (lens coding, remedy selection), each forced through a JSON schema and
validated in code. An autonomous agent (Claude Agent SDK, Python) is used only for the optional
cross-session assistant, which reaches data through the MCP server.

**Alternatives considered:**
- One agent with tools for every step: non-deterministic order, harder to test, privacy boundary
  enforced by prompt instead of code.
- No agent at all: loses natural-language exploration across sessions.

**Consequences:** Easier testing, cost control and privacy guarantees. More code to write for
orchestration. The agent's access is limited to MCP tools and guarded by hooks.

**Exam link:** Agentic architecture — prefer deterministic, programmatic control over agent loops
when the path is known.
