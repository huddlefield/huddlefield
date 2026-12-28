# 0013 — MCP server: read-only, pseudonymized tools with consent checked per call

**Status:** Accepted (2026-11-11). Builds on ADR 0001 (workflow, not agent), ADR 0002 (Python assistant only through
MCP), ADR 0007 (stable workspace pseudonyms) and ADR 0012 (consent per entry).

**Context:** M6 adds `Huddlefield.Mcp` so a coach can ask about stored sessions from Claude Desktop, Claude Code or the
Python assistant. Every MCP client is a Claude app, so everything a tool returns goes to a model: rule 2 now covers
tool results, and rule 5 covers every call. The store keeps no transcript or utterance text, but it does hold
identifying fields: `session.source` (the transcript file name, which often contains names), display names, aliases,
org positions and attestation sources. architecture.md lists a paid `run_lens` tool and an HTTP transport, and neither
one has a consumer that needs it in M6. Consent can narrow after a session is stored, and the model must never be the
one that records consent or resolves identity (rules 5 and 6).

**Decision:** We start the server as `huddlefield mcp --team <name> [--db <path>]` over stdio. It is bound to one
workspace and opens the store read-only (`Mode=ReadOnly`, `PRAGMA query_only`). In M6 it offers only free, read-only
tools: `list_sessions`, `get_session_metrics`, `get_findings` and `compare_sessions`. It has no write tools for people,
consent or links, and no paid tools. Results name people only by their workspace pseudonym (P3), and tools accept only
pseudonyms as arguments. The format is checked before any lookup, so a name gets `invalid_input` without being echoed.
An unknown pseudonym and one whose consent doesn't cover the call get the same `not_found` result, so a caller can't
tell whether someone exists or what they chose. `list_sessions` returns an opaque id, the `held_on` date and the lenses
stored; it gives no head count. No tool returns the source file name, transcript hash, display names, aliases, org
positions or consent source text, and no tool or resource exposes the pseudonym map. Tools return utterance ids, never
utterance text, and a text opt-in waits until transcripts are retained.

Every call reads each person's newest consent through the existing consent code:
- A session's metrics are returned only when every person counted in it is still stored and grants `group`. Otherwise
  the whole session is withheld with category `consent`, because the hidden person's share would be 100 % minus
  everyone else's.
- A finding returns only its stored fields (code, confidence, participants' pseudonyms, evidence ids). It is returned
  only when every one of its participants grants the lens's `consent_scope`; otherwise it is dropped and counted.
- Patterns need `group` from everyone in them.
- A person filter on `get_findings`, and `compare_sessions`, read a person's sessions together, so they need that
  person's `role_profile` as well as the scopes above. A query over one session doesn't need `role_profile`.
- Anything left out is counted ("1 finding not shown"), never named.

Failures are tool results with `isError` and `{category, retryable, message}`. The categories are `invalid_input`,
`not_found`, `consent`, `unavailable` and `internal`. A message never echoes arguments, names or exception text. Each
tool's description says when not to use it. The assistant's `PreToolUse` hook allows only these tools.

**Alternatives considered:**
- `run_lens` from MCP: a model would choose a paid call, and the transcript would skip the CLI's identity and consent
  steps.
- Write tools for consent and people: a model could record consent or confirm identity, which rules 5 and 6 forbid.
- Names in results, or names accepted as arguments: either one sends names or name-to-pseudonym pairs to a model
  (rule 2).
- Returning `source`: meetings are easier to recognise, but file names often carry names.
- An opt-in `get_utterances` that redacts a transcript file on the fly: a new redaction path, file access requested by
  a model, and a consent question for text, all for a feature that can wait.
- Trusting consent given at analyze time: a scope narrowed later would still be shown.
- Leaving out only the person without consent and counting them: their share can be worked out by subtraction.
- Counts but no shares once anyone is left out: the totals still narrow the gap, and there are more rules to test.
- A `team` argument on each tool: a model could steer access to other teams.
- Letting the SDK report exceptions: exception text can contain paths or names, and it has no retryable flag.
- Streamable HTTP now: it needs an auth and tenancy design before any consumer exists (YAGNI).

**Consequences:** Within the MCP server, rules 2 and 5 hold in code. A model sees no names and no text, gets no data
whose consent has lapsed, and can't spend money or change state through it. The coach maps P3 to a name locally
(`huddlefield people list`), and runs analysis and consent from the CLI. A single withdrawal hides that meeting's
metrics from Claude, although the CLI report still shows them. A person without `role_profile` never appears in
`compare_sessions`. Each call costs one local consent query. Out of the server's reach: names the coach types into
their own prompt, and the store file itself. Claude Desktop and Claude Code have file tools that could read the
SQLite file, and only the Python assistant has the `PreToolUse` hook. Step 5's setup must deny the store's folder to
those clients. architecture.md must drop `run_lens` for now and say stdio only and read-only. Watch: that every new
field in a tool result is checked against the never-returned list; that error paths stay scrubbed; that tests show a
name, an unknown pseudonym and a non-consenting pseudonym can't be told apart beyond `invalid_input`; and that
`run_lens`, a pair-trend tool, a text opt-in or HTTP each get an amendment or a new ADR first.

**Exam link:** Tool design and MCP: few sharply described read-only tools, typed inputs, structured errors with a
retryable flag, and privacy and consent enforced in the server's code rather than left to the model.

**Amended (2026-11-13, M6 Step 2):** `list_sessions` names only the lenses that *completed* for a session, as ids, not
every stored lens run with its status: a `skipped` run can mean someone declined that lens's consent scope, which no
result may let a caller infer. It returns at most 100 sessions, newest first, with `total` and `not_shown` counts
(counts of sessions, never of people).

**Amended (2026-11-13, M6 Step 3):** Rule 2 ("never send raw metrics history") was written for the analysis
pipeline, before this server existed; `compare_sessions` returns one person's numbers over many sessions, which is
such a history. The rule is narrowed (CLAUDE.md, architecture.md, Store CLAUDE.md): stored metrics never enter a lens,
synthesis or selection call, so each lens judgment stays independent of earlier results; they reach a model only as
this server's tool results, pseudonymized and checked against current consent per call (`role_profile` for anything
across sessions). Withdrawal limit: a withdrawal deletes the person's stored rows and hides them from every later
call, but numbers a coach's Claude app has already received stay in that conversation, under the coach's Claude plan
and its retention, and Huddlefield can't recall them. Consent form v1 doesn't say that stored numbers reach the coach's
Claude app at all, so a v2 template must say so, and say this limit, before the server is used on real people (plan.md).

**Amended (2026-11-13, M6 Step 3a):** `compare_sessions` takes one `person` and one `metric` (plus optional `from` and
`to`), not a list of people, so a mixed result can never show which pseudonym was refused. It returns at most 100
points, the newest, oldest first, and counts what it leaves out in `not_shown_consent` (a session someone in it no
longer allows) and `not_shown_limit` (over the cap). `get_session_metrics` withholds a whole session with category
`consent` and one fixed message when its head count no longer matches the stored rows (a withdrawal deleted some) or
anyone counted doesn't grant `group`, or when the rows don't add up to the session's totals (migration 0008 backfilled
the head count from the rows left, so a withdrawal before it would otherwise go unnoticed and the totals would give the
withdrawn person's numbers by subtraction); it returns no pair interruptions while the `pairs` decision is open.
"A query over one session doesn't need `role_profile`" is replaced: pseudonyms are the same in every meeting, so a
caller could call `get_session_metrics` once per meeting and rebuild the series `compare_sessions` refuses, and learn
that a refused pseudonym exists. In a single-session result, a person appears by pseudonym only when they grant
`role_profile`; everyone else gets a label for that result only (`anon-1`, `anon-2`…, ordered by their numbers, not by
pseudonym). `get_findings` (Step 3b) follows the same rule. Residual risk: someone who is the only labelled person in
several meetings, or whose numbers stand out, can still be guessed at; the labels stop exact linking, not inference.

**Amended (2026-11-13, M6 Step 3b):** `get_findings` takes `session_id`, `person` (at least one of the two), `lens`,
`from` and `to`. Each lens's consent scope is read from the shipped `lenses/*/lens.json` when the server starts; a lens
folder that can't be read is noted on stderr and its findings and patterns are never shown (fail closed), as is a
stored lens the server doesn't know. A pattern needs `group` **and** the lens's scope from everyone in it, not `group`
alone: a pattern is built from codes the lens scope covers, so someone who narrowed that scope but kept `group` must
not still appear in one. The result is grouped by meeting, newest first, with at most 300 findings and patterns in all
(the newest kept), counted in `not_shown_consent` and `not_shown_limit` like `compare_sessions`. People without
`role_profile` get `anon-N` labels per meeting in order of first appearance (earliest utterance id they are named at),
so they don't match `get_session_metrics`'s labels for the same meeting: ordering by numbers would need the metrics
rows and, when those are withheld, would leak a speaking-time rank. The scope is today's `lens.json` value, not the one the findings were
stored under (`lens_run` keeps the lens version, not its scope); no shipped lens has changed scope. Before any lens's
`consent_scope` changes, `lens_run` must store the scope it ran under (a migration) and `get_findings` must check that.

**Amended (2026-11-14, M6 Step 4):** The server also offers MCP resources and one prompt, all static data that reads
nothing from the store and so needs no consent check. `lens://<id>` holds a lens's lens.json metadata (framework,
version, citation, codes, pattern ids, consent scope) and the codes section of its prompt.md (the first heading after
`# Role`), never the rest of the prompt: its instructions are for the lens call, not for the coach's Claude. A lens
without that section has no resource (noted on stderr), and a test over the shipped prompts keeps the convention.
`playbook://<id>` holds a reviewed playbook entry (trigger in words, remedies with their audience, success check) as a
reference catalogue only: suggestions about a person still come only from `huddlefield analyze`, which matches the
trigger in code and checks `suggestions_about_me` (ADR 0012); the resource and the prompt both say so, and what a coach
types into their own prompt stays out of the server's reach, as for names. The `debrief` prompt takes one `session_id`
(a GUID, put back only in its parsed form) and returns a fixed template that walks the four tools and the lens
resources, so every number still comes through a consent-checked tool. An unknown URI is a protocol error
(`-32002`), an unknown prompt or a bad argument `InvalidParams`, each with a fixed message that never echoes input.
The CLI loads the lenses and the playbook through the Llm loaders and passes them to the server, so Mcp still never
references Llm; only `Huddlefield.Mcp.Tests` does, to load the shipped folders. `LensDefinition` gains `Citation`.

**Amended (2026-11-14, M6 Step 5):** The client setup denies the store's folders as the Consequences require:
`.claude/settings.json` denies `Read` and `Edit` on `~/.huddlefield/**` and `./.huddlefield/**` (`Read` also covers Grep
and Glob) and `Bash(sqlite3 *)`; `docs/mcp-clients.md` tells the coach to copy the home-folder rules to user settings
and never to grant Claude Desktop a folder that contains the store. Pattern rules are best effort: a generic shell read
(`Get-Content`) can't be listed exhaustively and native Windows has no command sandbox, so this residual route is named,
not closed. The CLI prints names, so Claude Code runs it without a prompt only with `--db .huddlefield/...` (the
synthetic try-out store); any other store asks first, and CI fails on a broader CLI allow rule. The Python assistant
(Step 6) gets no shell. `.mcp.json` defaults to the try-out store, and the server sends static `instructions` at
initialize (the user is the coach; people are pseudonyms the coach maps locally; no text).

**Amended (2026-11-15, M6 Step 7):** The assistant runs as a coordinator with two Agent SDK subagents, so "the hook
allows only these tools" becomes a rule per calling agent. The coordinator may call only the built-in `Agent` tool,
and only with `subagent_type` `researcher` or `writer`, a text task and no other field than a description and
`run_in_background: false` (no `model`, `effort`, `cwd` or `isolation`, which would override the definition or move
the run, such as to a remote environment); the researcher may call only the four tools; the writer may
call nothing. Any other agent type (the CLI's `general-purpose` and the like), a subagent inside a subagent, and a
hook input with only one of `agent_id`/`agent_type` are denied. The SDK's `tools` keeps only `Agent`, and
`allowed_tools` is `Agent` plus the four tools. Tool results reach only the researcher's context; the coordinator gets
its summary and the writer's draft, both from the same tool results, so nothing new reaches a model. Claude Code's
auto memory and `CLAUDE.md` loading are switched off for the run, because the live init showed auto memory on despite
`setting_sources=[]`. Rejected: two code-orchestrated runs (researcher with a schema-checked summary, then a writer
with no tools), which keep `Agent` off the allowlist but aren't subagents, the step's aim; and letting the
coordinator call the four tools too, which would put raw tool results in its context and make the split advisory.
A new agent type or a tool for the writer needs the allowlist and this ADR changed together.

**Amended (2026-11-16, M6 close):** Anonymous labels that tie (same speaking numbers in `get_session_metrics`, same
first utterance in `get_findings`) are ordered by a per-meeting key, the SHA-256 of the session id and person id, not
by person id alone, which would put two tied people in the same order in every meeting and so link them. `list_sessions`
orders same-day meetings latest analysed first, as `get_findings` does. A JSON `null` for an optional argument counts
as absent. The Huddlefield server never holds the API key: the assistant's server config sets
`HUDDLEFIELD_ANTHROPIC_API_KEY` and `ANTHROPIC_API_KEY` to empty (the SDK's CLI merges a server's `env` over what it
inherits; checked with a stub server), and the startup check does the same. A test pins the server project's
references to Core, Store and `ModelContextProtocol.Core`.

**Amended (2026-11-17, M7 Step 0):** Consent template v2 tells people that their stored numbers and codes reach the
coach's Claude app under their code, never their name or words, only for the scopes they agreed to, and that a
withdrawal can't recall what that app already received. The server enforces it: a person grants nothing to any tool
unless their newest record names template v2 or later (`Consents.FirstTemplateCoveringClaudeApp`). A signed form names
its template; `consent verbal` and `consent attest` now store the wording read out or referred to. `--template` is
required on all three, with no default, so an old form, verbal yes or agreement entered later can't pick up the newest
wording and unlock this server for someone never told about it. So a record from before this step, verbal or attested without a template, or on v1,
is "not shown (consent)" here while `analyze` still honours it. v1 stays byte-identical (a test pins its hash). The
completeness check ("the rows add up to the session's totals", Step 3a) moves to the Store as
`SessionMetrics.Complete`, next to the migration 0008 backfill that needs it; a speaker withdrawn before 0008 with no
words and no seconds leaves the totals matching, which is safe because nothing of theirs can be derived.

**Amended (2026-11-17, M7 Step 0b):** This replaces Step 3b's "the scope is today's `lens.json` value". Migration 0009
stores with each lens run the `consent_scope` it was checked under (`lens_run.consent_scope`). `get_findings` shows a
finding only when everyone it names grants **both** that stored scope and the lens's current `lens.json` scope, and a
pattern also needs `group`. So changing a lens's scope in either direction never widens what is shown: a widened lens
keeps its old findings behind the narrower scope they were collected under, and a narrowed one hides them behind the
new one. A run stored before 0009 has no stored scope (NULL, no backfill, since lens ids in a migration would be wrong
for a local or renamed lens) and is checked on the current scope alone, exactly as before. A lens the server doesn't
know is still withheld, whatever was stored.

**Amended (2026-12-25, M8):** The Python assistant prints its answer with names, because the coach reading P1 has to look
up each person by hand. Once the run has ended it reads `huddlefield people list` and replaces the pseudonyms on the
coach's machine, so no stored name is in the process while a model is called, and rule 2 holds as before. `--codes`
prints the answer as Claude wrote it. `anon-N` labels are never resolved: they stand for people who don't grant
`role_profile`. The names come from the CLI, not from a new MCP tool or resource, which any Claude client could call. If
they can't be read, the paid answer is printed with pseudonyms and a fixed note. Rejected: a pseudonym key under the
answer (the coach still translates, and the names are on screen anyway), and codes by default. An answer with names
is for the coach; who else may see one is a consent question that form v3 doesn't settle. Still open: a name the coach
types into the question is sent as typed.

**Amended (2026-12-25, M8, second):** The coach can type names and ask follow-ups. This replaces two sentences of the
earlier 2026-12-25 amendment: names are now read **before** a question is sent, so they are in the assistant's process
while a model is called, and a typed name no longer goes out as typed. The only coach text handed to the Agent SDK is
the question after `with_codes` has replaced the names, labels and words of them it recognizes. If the names can't be
read, nothing is sent. The coach sees the coded question and presses Enter before every send, because code can't
recognize everything: a misspelled name, a short form that isn't a label, or someone outside the workspace stays as
typed. A name that fits two people is refused, not guessed. An uncapitalized word that is also a name ("mark") stays a
word and is pointed out. `--yes` (scripts) skips the question, and also sends nothing when such a word is there.
A follow-up is a new run that carries the earlier coded questions and answers (at most 12,000 characters, in memory
only), so the $1.00 cap stays per question. Consent is still checked per tool call, but an earlier answer is not a tool
call: before each follow-up, and again after the coach presses Enter, the assistant compares `people list` and
`consent list` with the last read. Any change, or a failed read, clears the earlier exchanges. One gap is accepted: a
consent withdrawn and recorded again in the same words on the same day, between two questions, looks unchanged. The
coordinator is told never to treat an `anon-N` label from one answer as the same person in another. The SDK's CLI no
longer saves the run's transcript on the coach's machine (`CLAUDE_CODE_SKIP_PROMPT_HISTORY`). Rejected: one open SDK
session (its memory can't be cleared when consent changes, and its caps cover the whole session) and asking only when a
name was replaced (a misspelled name would go out unseen).

**Amended (2026-12-27, M8):** ADR 0019 adds a second assistant, `huddlefield ask`, in .NET. It is one more client of this
server, run in process over the same tools, so what a model can receive doesn't change: the coded question, the earlier
coded exchanges and these tools' results. The rules of the two 2026-12-25 amendments apply to it too, with three
differences: names and consent are read from the store instead of from `people list` and `consent list`, and the tool
boundary is the list of tools each call is given plus a check in the loop, instead of the Agent SDK's hook; and the server shares its process with
the API key and the names (ADR 0019 says why that is accepted).

**Amended (2026-12-27, M8, second):** The consent form a record must be on depends on the client: v2 or later for a Claude
app, v4 or later for `huddlefield ask`, which earlier forms don't describe (ADR 0020).
