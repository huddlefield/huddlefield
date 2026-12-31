# 0019 — The assistant moves into the app as `huddlefield ask`

**Status:** Accepted (2026-12-27). Replaces the Python part of ADR 0002; amends ADR 0001 (what runs the open questions)
and ADR 0013 (a second client of the MCP server).

**Context:** ADR 0002 put the assistant in Python because the Claude Agent SDK exists only for Python and TypeScript
(still true in December 2026), and weighed all-.NET only as driving Claude Code headless from C#. It missed a third way:
the official `Anthropic` package already in `Huddlefield.Llm`, with a tool loop of our own. The assistant uses four
read-only tools and none of what the Agent SDK adds (files, shell, settings, sessions); most of its options switch those
off. The price is a second language, a second install and a bundled Claude Code binary of about 350 MB that we may not
ship ourselves (ADR 0016).

**Decision:** `huddlefield ask "question" --team <team>` answers open questions in .NET. The CLI runs the unchanged MCP
server in process, on the read-only store, and connects to it as a client; it refuses to start unless the server offers
exactly the four expected tools. Code, not a model, fixes the order: a researcher that may call only those tools (at most
12 rounds), then a writer with no tools that sees the question (with a follow-up's earlier coded exchanges) and the researcher's
summary. The loop lives in
`Huddlefield.Llm` behind `IChatClient` and gets its tools from the CLI, so `Llm` still knows nothing of MCP or the store,
and `Mcp` nothing of `Llm`. Before each model call the app adds the most that call could cost to what the question has
cost so far, and stops if that passes $1.00; a model without a known price is refused. A call Claude
declines stays declined: a fallback model bills at its own price and hides the declined attempt's tokens, so the cap could
count neither. `Huddlefield.Privacy` turns names
into pseudonyms before anything is sent and back on the coach's screen (`QuestionNames`). The coach's confirmation, the
in-memory follow-ups and their clearing when a name, code or consent changes work as ADR 0013 says. The Python assistant
stays in the repo, with its tests, and gets only safety and correctness fixes. Releases don't ship it (decided
2026-12-27, below).

Two rules get a stated exception, for `ask` only. The researcher picks its own lookups and the writer answers in free
text, so neither is the bounded, schema-checked judgment of rules 1 and 3; as with the Python assistant, what holds
instead is the tool list, the consent check on every call, the caps, and that nothing it writes is stored. The analysis
pipeline keeps both rules. And ADR 0013 keeps the API key away from the server's process: here one process holds the key,
the names and the server. `Mcp` still can't reference `Llm`, reads no key and makes no network call, and its results are
the same as for any other client.

**Alternatives considered:**

| Option | Gain | Cost |
| --- | --- | --- |
| **Own loop on the official package (chosen)** | One install, one language, no new packages; the order is fixed in code | We build the loop, the cost cap and their tests |
| Keep Python only | No work; practice with the Agent SDK | Two languages, two installs, the bundled binary |
| Drive the Claude Code CLI from C# | The SDK's loop, caps and hooks | Coaches must install Claude Code; its defaults still have to be switched off |
| A community .NET port of the Agent SDK | Little code | Unofficial or unverified; runs the same binary |
| The package's beta tool runner | Less code for the loop | Beta; bypasses `IChatClient`; no hook to check the cost before a call |

**Comparison (2026-12-27):** both answered the same three questions once each on the synthetic try-out store (Sonnet, no lens
results). The findings and numbers were the same, and those checked matched `trend person`. `ask` cost about $0.09 in total and
took 15 to 19 seconds a question; the Python assistant cost $0.31 and took 45 to 52. So releases carry only `huddlefield ask`
(amends ADR 0016): one install, no Python and no bundled Claude Code binary. Not compared: follow-ups and lens findings.

**Consequences:** Two copies of the name rules (`QuestionNames` and `names.py`) must change together; the same test cases
run on both. No rule catches every name: a misspelled one, someone outside the workspace, a name behind a company
("Acme - Dana Lee"), a word-name in lower case ("do" for Do) or the team's own name stays as typed, so the coach sees the coded question before
it goes. Merging two people now keeps the other's name as a label, or neither redaction nor `ask` would know it. Prices must be kept current, since the cap depends on them. The cap
doesn't see a call that failed or timed out and was sent again by the SDK, should Anthropic bill it. An answer can differ from the Python one, because
no coordinator rewrites the question. The data sent, and to whom, is the same as with
the Python assistant, so consent v3 stays for now; but it speaks of a Claude app whose conversations the coach can delete, and
`ask` leaves none to delete. The next form version should say so (M8 plan). The coach guide says it under Withdrawal.
Replaced by ADR 0020 (2026-12-27): form v4 describes `ask`, and `ask` needs it.

**Exam link:** Agentic architecture — when the order of the steps is known, fix it in code and leave the model only the
open part, which here is what to look up.

**Amended (2026-12-30, M8):** The Python assistant is removed from the repo, with its two CI jobs, its tests and Python in the
developer setup. This replaces "stays in the repo, with its tests" above. Releases already left it out, nothing else used it,
and every change to the name rules had to be made and tested twice. `QuestionNames` is now the only copy, and its tests keep
the shared cases. Lost: a working Claude Agent SDK example, which stays in the git history (last on `main` in commit `d276d5b`).
