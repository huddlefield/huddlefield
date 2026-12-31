# 0002 — .NET 10 core, Python only for the Agent SDK assistant

**Status:** Accepted (2026-10-10); the Python assistant part is replaced by ADR 0019, and its code was removed on 2026-12-30

**Context:** The author's strongest stack is C#/.NET, and the Teams/Graph and Entra ID
integration is natural in .NET. Anthropic ships an official C# SDK for the Messages API, but the
Claude Agent SDK exists only for Python and TypeScript. .NET 8 support ends in November 2026.

**Decision:** Build the core, CLI, API and MCP server on .NET 10 LTS using the official `Anthropic`
NuGet package behind `Microsoft.Extensions.AI.IChatClient`. Build the optional cross-session
assistant in Python with the Claude Agent SDK, talking to the core only through MCP.

**Alternatives considered:**
- All Python: loses the author's strengths and the Graph/Entra fit.
- All .NET: no Agent SDK; would need to drive Claude Code headless from C#.
- .NET 8: support ends within weeks of starting.

**Consequences:** Two languages in one repo, two CI jobs. The boundary (MCP) is explicit and
testable. Provider can be swapped behind IChatClient.

**Exam link:** Tool design and MCP — expose capabilities once through MCP so any client reuses them.
