# Huddlefield — Implementation Plan

Exported from the shared doc on 2026-10-10. This is the full plan with explanations and prompts;
`docs/plan.md` is the short checklist Claude ticks as work completes.

## How to use this plan

You build Huddlefield with Claude Code as your pair programmer, and the way you work with it is itself the exam practice. Phase 0 sets up the machine and the repo; each milestone after that is a small, verifiable slice.

**The working loop for every step:**

1. **Plan.** Start the step in plan mode (Shift+Tab twice in the terminal, or the mode picker in VS Code). Paste the step's prompt from this doc. Claude reads the code and proposes a plan without editing anything.
2. **Approve or redirect.** Read the plan. Correct anything wrong before approving; this is cheaper than fixing code.
3. **Build.** Claude edits files. The hooks block secrets and flag any Anthropic SDK use outside `Huddlefield.Llm` automatically.
4. **Verify.** Claude runs build, test and format check (allowed without prompting by `.claude/settings.json`). Don't accept "done" without seeing the results.
5. **Review.** Ask: "Use the architecture-reviewer subagent on the staged changes." It runs in its own context and reports rule violations.
6. **Commit.** Claude proposes a message; committing asks for your approval.
7. **Reflect (5 minutes).** Note in a learning log what Claude got wrong and which configuration would have prevented it. That note usually becomes a CLAUDE.md line, a skill or a hook, and it's the habit the exam rewards.

**Rule of thumb:** one milestone item per Claude Code session. Use `/clear` between items so old context doesn't leak into new work.

## Phase 0a — Accounts and keys

You need two separate Claude credentials, because they pay for different things.

| What | Used by | How |
| --- | --- | --- |
| Claude Pro or Max subscription | Claude Code (your pair programmer) | Sign in when you first run `claude`. The free plan doesn't include Claude Code. |
| Claude Console API key | Huddlefield itself (the app's lens calls) | Create at platform.claude.com. Set a monthly spend limit (e.g. $20) for development. |
| GitHub account | Repo, Actions, releases | `gh auth login` after install |
| Azure subscription | Not needed until the hosted tier (M7+) | Skip for now |

**Keep the two Claude credentials apart.** If `ANTHROPIC_API_KEY` is set in your environment, Claude Code offers to use it instead of your subscription, which would bill development chatter to the API key. So the app reads its key from `HUDDLEFIELD_ANTHROPIC_API_KEY` instead (store it as a user environment variable; the setup script prints the command). CLAUDE.md records this rule.

## Phase 0b — Install tools on Windows 10

Claude Code supports Windows 10 version 1809 or later and runs natively in PowerShell, without WSL. Git for Windows is recommended: with it, Claude Code uses Git Bash for its shell tool, and the starter kit's hooks rely on that.

**What gets installed:**

| Tool | Why | winget id |
| --- | --- | --- |
| Git for Windows | Version control; Git Bash for Claude Code | `Git.Git` |
| .NET 10 SDK | Core, CLI, tests (LTS until Nov 2028) | `Microsoft.DotNet.SDK.10` |
| Python 3.12 | Assistant package only (M6) | `Python.Python.3.12` |
| GitHub CLI | Repo, PRs, Actions secrets | `GitHub.cli` |
| VS Code + C# Dev Kit, Python, Claude Code extensions | Editor | `Microsoft.VisualStudioCode` |
| Claude Code | Pair programmer; native installer auto-updates | `irm https://claude.ai/install.ps1 \| iex` |

**Steps:**

1. Unzip the starter kit so its contents sit at the repo root, e.g. `C:\dev\huddlefield\CLAUDE.md`.
2. In PowerShell 7, from that folder: `pwsh -NoProfile -File scripts/setup-dev.ps1`. It installs only what's missing and is safe to re-run.
3. Open a **new** terminal so PATH changes apply.
4. Check: `git --version`, `dotnet --list-sdks` (shows 10.0.x), `claude --version`, then `claude doctor` for an install health check.
5. `gh auth login`.
6. Set the app key: `[Environment]::SetEnvironmentVariable('HUDDLEFIELD_ANTHROPIC_API_KEY','<key>','User')`.

The setup script and hooks were reviewed but not executed before handoff, because PowerShell wasn't available in the environment that wrote them. If anything fails, paste the error into Claude Code and ask it to fix the script: that's a good first exercise.

## Phase 0c — Create the repo and add the starter kit

The project started in a private repo. The public one starts from one clean commit in M8 (ADR 0018).

```powershell
cd C:\dev\huddlefield
git init -b main
git add .
git commit -m "M0: add starter kit (CLAUDE.md, .claude config, docs)"
gh repo create huddlefield --private --source . --push
```

**Check before the first commit** that `.gitignore` excludes `.claude/settings.local.json`, `.env*` and local data (`.huddlefield/`, `*.db`). Real transcripts must never enter the repo, even a private one.

**Branch protection (later, once CI exists in M1):** require the `ci` check to pass before merging to `main`. Work on short branches named after the milestone item, e.g. `m1/vtt-adapter`.

## Phase 0d — Tour the Claude Code configuration

About an hour. The aim is to see each configuration layer working before you rely on it; this covers most of the Claude Code configuration domain (20% of the exam).

Start `claude` in the repo root (or open the folder in VS Code and use the Claude Code panel), then:

1. **Memory.** Run `/memory`. You'll see the project CLAUDE.md and your user-level `~/.claude/CLAUDE.md`. Put personal preferences (e.g. "explain C# idioms briefly; I know .NET well") in the user file, not the project one. *Learn:* the memory hierarchy and what is shared through git versus personal.
2. **Permissions.** Run `/permissions`. Find the allow, ask and deny rules from `.claude/settings.json`. Ask Claude to read `.env`; it should be refused. *Learn:* rule precedence (deny wins), and project versus local settings.
3. **Hooks.** Run `/hooks` to see both hooks. Test the secret guard: ask Claude to create `test.txt` containing `sk-ant-` followed by twenty x's. The write should be blocked with the guard's message. Then clear the conversation with `/clear`. *Learn:* hooks enforce rules in code; CLAUDE.md only asks.
4. **Skills.** Run `/skills`. You should see `scaffold-solution`, `new-lens`, `adr` (yours to invoke) and `lens-authoring` (only Claude invokes it, and only when touching `lenses/`). *Learn:* invocation control and `paths`.
5. **Subagents.** Run `/agents` and find `architecture-reviewer`. Note its restricted tool list and its own model setting. *Learn:* context isolation and least privilege.
6. **Plan mode.** Press Shift+Tab until plan mode shows, then ask "How would you implement milestone 1?". Claude reads `docs/plan.md` and plans without editing.
7. **Headless mode.** In a plain terminal: `claude -p "List the architecture rules in CLAUDE.md as one line each" --output-format json`. This is how Claude Code runs in CI later. *Learn:* the `-p` flag — a frequent exam trap.

If a hook doesn't fire on Windows, run `claude doctor` and check that Git Bash was found.

## What's in the starter kit

| File | Purpose | Exam domain |
| --- | --- | --- |
| `CLAUDE.md` | Project memory: stack, layout, commands, 7 architecture rules, working style | Claude Code configuration |
| `.claude/settings.json` | Allow/ask/deny permissions; registers the two hooks | Claude Code configuration |
| `.claude/hooks/guard-secrets.ps1` | Blocks writing keys or `.env` files (PreToolUse, exit 2) | Claude Code configuration |
| `.claude/hooks/check-llm-boundary.ps1` | Flags Anthropic SDK use outside `Huddlefield.Llm` (PostToolUse) | Agentic architecture |
| `.claude/skills/scaffold-solution` | Exact commands to create the solution and projects (manual only) | Claude Code configuration |
| `.claude/skills/lens-authoring` | Lens rules; Claude loads it automatically for `lenses/**` | Prompt engineering |
| `.claude/skills/new-lens` | `/new-lens <id> <framework>` workflow with arguments | Prompt engineering |
| `.claude/skills/adr` | `/adr <title>` writes a numbered decision record | Context management |
| `.claude/agents/architecture-reviewer.md` | Read-only reviewer subagent with its own model and tools | Agentic architecture |
| `scripts/setup-dev.ps1` | Installs missing dev tools via winget | — |
| `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig` | .NET 10, warnings as errors, central package versions, style | — |
| `docs/architecture.md` | Full architecture sketch, with Mermaid diagrams | — |
| `docs/implementation-plan.md` | This file | — |
| `docs/plan.md` | Short milestone checklist Claude reads and ticks | Context management |
| `docs/adr/0001`, `0002` | Workflow-not-agent; .NET core with Python assistant | Agentic architecture |
| `docs/lenses.md` | Lens catalogue | — |
| `samples/team-sync.vtt` | Synthetic 3-person meeting for M1 tests | — |

**Design note:** CLAUDE.md stays short (always loaded, costs tokens every turn) and points to the docs instead of copying them; Claude reads `docs/architecture.md` only when a task needs it. Procedures live in skills (loaded only when used). Rules that must never be broken live in hooks and permissions (enforced in code). Knowing which layer a rule belongs in is a recurring exam theme.

## Milestone 1 — Walking skeleton, no AI

**Goal:** `huddlefield analyze samples/team-sync.vtt --team demo` prints a Markdown report of talk share, turns, interruptions and questions. No model calls yet, so every result is deterministic and testable. This is the base every lens builds on. Expect 4–6 evenings.

### Step 1 — Scaffold the solution

In Claude Code: `/scaffold-solution`

*Done when:* build, test and format check all pass, and the commit "M1: scaffold solution" is in. Watch how Claude follows a skill's exact commands rather than improvising, and how the `ask` permission rules prompt you for `dotnet new` and `git commit`.

### Step 2 — The Session model

> Plan mode. In Huddlefield.Core, add immutable records for the normalized transcript described in docs/architecture.md: Session (id, title, start time, source, language, participants, utterances, adapter warnings), Participant (id, display label, pseudonym, conversation role) and Utterance (id like u0001, participant id, start/end seconds nullable, text, overlap flag). No I/O. Add unit tests for invariants: utterance ids unique, every utterance's participant exists.

*Done when:* tests cover the invariants and Core still references no other project or package.

### Step 3 — VTT adapter, tests first

> Plan mode. Write failing tests first in Huddlefield.Ingest.Tests for a VttAdapter that reads samples/team-sync.vtt. Expected: 3 participants (Dana Lee, Sam Ortiz, Priya Nair), 10 utterances in order, correct start/end seconds, speaker taken from the `<v Name>` tag, and utterance 4 (Dana, starts 20.4s) marked as overlapping utterance 3 (Priya, ends 21.0s). Also test a cue with no speaker tag, which should produce an adapter warning. Then implement the adapter until the tests pass.

*Done when:* the tests were seen failing before the implementation existed. *Learn:* tests-first gives Claude an objective target, the most reliable way to keep it on track.

### Step 4 — Turn-taking metrics

> Plan mode. In Huddlefield.Core add a TurnTakingMetrics calculator: per participant talk share (by speaking seconds and by words), number of turns, interruptions given and received (an utterance that starts before the previous speaker's utterance ends), and questions asked (utterance text containing '?'). Pure functions, no I/O. Tests use the Session parsed from the sample, with expected values you calculate by hand in the test comments.

*Done when:* you've checked at least one expected number yourself. For the sample, Dana interrupts Priya once.

### Step 5 — CLI and report

> Plan mode. Make Huddlefield.Cli a `huddlefield analyze <file> --team <name>` command using System.CommandLine. It runs: VttAdapter → TurnTakingMetrics → a Markdown report (table of per-person metrics plus a list of interruptions with timestamps). Add a snapshot test of the report using the Verify library. Package the CLI as a dotnet tool named huddlefield.

*Done when:* `dotnet run --project src/Huddlefield.Cli -- analyze samples/team-sync.vtt --team demo` prints the report, and `dotnet pack` produces the tool.

### Step 6 — CI on GitHub Actions

> Plan mode. Add .github/workflows/ci.yml: on pull request and on push to main, run on windows-latest and ubuntu-latest, set up .NET from global.json, restore, build with -warnaserror, test, and run dotnet format --verify-no-changes. Then a CLI smoke test: run `dotnet run --project src/Huddlefield.Cli -- analyze samples/team-sync.vtt --team demo` and fail unless it exits 0 and prints "# Conversation report: demo". Cache NuGet packages. No secrets needed.

*Done when:* a PR shows a green check on both runners. Then turn on branch protection for `main`.

### Step 7 — Record the decision

In Claude Code: `/adr Normalized Session schema as the only input to lenses`

### Step 8 — Close the milestone

1. "Use the architecture-reviewer subagent on the last five commits."
2. Tick M1 in `docs/plan.md`, then tag: `git tag v0.1.0` and `git push --tags`.
3. In your learning log, list each time Claude needed correcting and what config change would have prevented it. Make those changes now.

## Milestone 2 — First Claude lens

**Goal:** `huddlefield analyze samples/team-sync.vtt --team demo --lens kantor` adds Kantor findings (move, follow, oppose, bystand) to the report, produced by Claude from redacted, pseudonymized text only. Names never leave your machine. This is where prompt engineering and structured output (20% of the exam) get hands-on.

**Decisions made while planning (2026-10-17):**
- Lens output uses **structured outputs** (`output_config.format` with the lens `schema.json`), not forced `tool_choice`: Sonnet 5.5 and Opus 5.5 reject forced tool use with a 400. The choice is contained in `LensRunner`, so switching to a tool with `tool_choice: auto` later touches one class (ADR 0004).
- Structured outputs and strict tools share the same schema limits (no `minItems`, `maxLength`, `minimum`…): strip those before sending and check them in code.
- Live API tests are opt-in only (`HUDDLEFIELD_LIVE_TESTS=1`); `dotnet test` and CI replay recorded responses. A scheduled live gate comes with M7.
- Lenses are opt-in on the CLI (`--lens`), so a plain `analyze` never spends money.
- Every live run uses your API key and costs money: Claude asks before each one.

Each step: short plan → your approval → tests first → build/test/format → architecture-reviewer → branch + PR with green CI.

### Step 0 — Record the output decision
In Claude Code: `/adr Structured outputs instead of forced tool_choice for lens results`. Then update `docs/architecture.md` (Structured output, Data flow) and the `lens-authoring` skill to match.

### Step 1 — Privacy: RedactedSession
> Plan mode. In Huddlefield.Privacy add a Redactor that turns a validated Session into a RedactedSession: participants get required pseudonyms P1…Pn in order of first appearance; no display labels, title, source or adapter warnings are carried over; participant names inside utterance text (full name and each name part, case-insensitive, whole words) become their pseudonyms; emails and phone numbers become [email] and [phone]. The pseudonym map stays in memory, is never serialized, and is only used later to re-identify the report. Tests prove no real name from the sample survives anywhere in the RedactedSession.

*Done when:* the "no name survives" test passes on the sample and on a session whose text mentions participants by first name. Gap logged: organisations and places are not redacted yet (NER needs a non-Python option).

### Step 2 — Model plumbing
> Plan mode. In Huddlefield.Llm only: add the `Anthropic` and `Microsoft.Extensions.AI` packages, an IChatClient factory reading `HUDDLEFIELD_ANTHROPIC_API_KEY`, and a LensRunner that takes a RedactedSession, a lens prompt and schema, calls the model with structured output, validates the JSON against the schema in code, drops findings citing unknown utterance IDs, retries once with the specific error, and otherwise returns "inconclusive". Use the `/claude-api` skill for current SDK patterns. Start with a spike that checks the SDK's IChatClient passes structured output, prompt caching, effort and refusal fallbacks through; if not, use its native-request escape hatch inside LensRunner.

*Done when:* LensRunner tests pass with a fake IChatClient covering valid output, schema failure → retry → success, unknown evidence IDs dropped, and two failures → inconclusive. `check-llm-boundary` stays quiet.

### Step 3 — ILens and the pipeline orchestrator
*Done as ADR 0005: a lens is a `LensDefinition` run by one `ILensRunner`; there is no per-lens `ILens` type.*

> Plan mode. In Huddlefield.Core add the ILens contract (requirements, metrics, request building, validation) and a pipeline orchestrator that fixes the order: validate → redact → metrics → lenses → validate → re-identify → report. Core defines the abstractions; Privacy and Llm implement them. AnalyzeCommand only wires and calls the orchestrator.

*Done when:* the orchestrator is tested with fakes, and the M1 report is unchanged when no lens is selected.

### Step 4 — The Kantor lens
In Claude Code: `/new-lens kantor "Kantor Four-Player Model"`. You supply the code definitions and two worked examples; Claude builds lens.json (Sonnet 5.5, effort medium), prompt.md, schema.json and the fixture set.

### Step 5 — Recorded response and contract test
One live run on the Kantor fixture `01-offsite-compliance` (with your approval), saved as its recorded response; the 64-second `samples/team-sync.vtt` is below the lens's 2-minute minimum. The contract test replays it: schema valid, every finding cites existing utterance IDs, codes match the expected labels closely enough to be useful.

### Step 6 — Live smoke test
A test marked `[Trait("live","true")]` that only runs when `HUDDLEFIELD_LIVE_TESTS=1` is set: `HUDDLEFIELD_LIVE_TESTS=1 dotnet test --filter live=true`. Run it after prompt, schema or SDK changes and before a release. Built together with Step 5 (`LensLiveTests`): adding `HUDDLEFIELD_RECORD_FIXTURES=1` writes each live answer to the fixture's recorded.json, which is how Step 5's recording is made.

### Step 7 — Prompt caching
Mark the lens system prompt for caching, run twice, and compare `cache_read_input_tokens`. If it stays zero, check the model's minimum cacheable prompt length before assuming a bug. This is a concrete context-management lesson.

### Step 8 — CLI and report
`analyze … --lens kantor` runs the lens through the orchestrator. The report adds a Kantor section: act shares per person and findings with timestamps as evidence, names restored locally. Add the first AnalyzeCommand tests (unknown lens, missing API key, inconclusive lens).

### Step 9 — Close the milestone
Architecture-reviewer over the M2 commits, learning-log entry, tick `docs/plan.md` (mark M2 `(done, v0.2.0)`, move `(current)` to M3), tag `v0.2.0`.

M2 is where hooks earn their keep: if Claude tries to call the SDK from the CLI for convenience, `check-llm-boundary` stops it.

## Milestone 3 — Store, people and trends

**Goal:** analysing a team's second, third and fourth session links each speaker to the same person,
checks every person's consent before any analysis, keeps per-person and per-pair numbers and findings
in a local SQLite store, and the report shows how each person's pattern is developing across sessions.
Transcripts are not stored. This is where context management gets hands-on: trends come from small
stored numbers, never from re-reading old transcripts.

**Decisions made while planning (2026-10-20):**
- Data access is **Microsoft.Data.Sqlite with plain SQL and numbered migration scripts**. EF Core is too heavy and hides the SQL; Dapper is not needed for about ten tables. Checked: Microsoft.Data.Sqlite 10.0.13 (MIT) pulls Microsoft.Data.Sqlite.Core and the SQLitePCLRaw 2.1.13 bundle (Apache-2.0, native SQLite for Windows and Linux); no deprecation or vulnerability flags.
- All database I/O lives in a new **`Huddlefield.Store`** project; Core stays free of I/O. Needs an ADR, because architecture.md's layout does not list it yet.
- **Pseudonyms are stable per workspace** (P1 stays P1 for the life of the workspace), as architecture.md says. Identity resolution fills `Participant.Pseudonym` from the store and the redactor uses it when set. Touches ADR 0003, so it needs an ADR.
- **Identity questions are non-interactive:** `analyze` stops and lists unresolved labels with suggested matches; the coach answers with `huddlefield people link …` or `--new` and runs again.
- **Consent forms are plain text** (Markdown); the coach prints or converts them. `consent record --file` stores the signed file's hash and a copy. No PDF library.
- M3 stores **no transcripts** and no quotes: only workspace, people, aliases, consent, numbers and findings. Retention comes when transcripts are stored.

Each step: short plan → your approval → tests first → build/test/format → architecture-reviewer → branch + PR with green CI.

### Step 0 — Record the decisions and set up the data-layer tooling
In Claude Code: `/adr Local SQLite store in a Huddlefield.Store project` and `/adr Stable workspace pseudonyms and code-plus-coach identity resolution`. Then add a nested `src/Huddlefield.Store/CLAUDE.md` (data-layer rules: plain SQL, numbered migrations, no transcripts, parameterised queries only) and a `new-migration` skill.

*Done when:* both ADRs are accepted, and architecture.md's layout and data model match them.

### Step 1 — Hardening from the M2 close review
> Plan mode. Before building on the M2 code: link lens findings to participants by id, not display label, in `Reidentify` and the report; escape "P1"-like text and `</transcript>` in transcripts before redaction; in `AnalysisPipeline`, drop a finding whose participant is not the speaker of its first evidence utterance; add a cross-project test (fake chat client + `PrivacyRedactor` + pipeline) asserting no name or map entry is in the captured request; add a simple rule-4 check that flags personality or diagnosis words in a rationale.

*Done when:* the tests prove each point, and two participants with the same display label no longer merge in the report.

### Step 2 — The store
> Plan mode. Add `Huddlefield.Store` with a migration runner (numbered `.sql` scripts, a schema-version table) and the first tables: `workspace`, `person`, `person_alias`. The database defaults to `~/.huddlefield/huddlefield.db` and can be overridden for tests. Add `huddlefield workspace init <team>`.

*Done when:* migrations run on an empty and on an up-to-date database, and the store tests use a temporary database only.

### Step 3 — Identity resolution
> Plan mode. In code, never by asking the model (rule 6): an exact alias match links a speaker label to a person automatically; a close match ("S. Chen", "Chen, Sarah") becomes a suggestion; anything else is unresolved. `analyze` stops with the unresolved labels and suggestions. Add `huddlefield people list / link / new / merge`. Resolved participants carry their stable workspace pseudonym into redaction.

*Done when:* a second session with the same names reuses the same people and pseudonyms, and an unknown label stops the run with a clear list.

### Step 4 — Consent records
> Plan mode. Add the `consent` table and `huddlefield consent new` (plain-language form from a versioned template), `record --file` (scopes, method, hash and copy of the signed file), `verbal` (attestation, labelled weaker evidence), `attest --team` (one `coach-attested` record per named member; ADR first, see architecture.md, Consent) and `withdraw`.

*Done when:* each command's records carry who, when, which scopes, the method and the evidence reference, and withdrawal takes effect at once.

### Step 5 — Consent check in the pipeline
> Plan mode. Add a consent policy to Core and apply it in `AnalysisPipeline` before redaction (rule 5): each lens declares `consent_scope` (read from lens.json into `LensDefinition`), turn-taking needs `group`, and an unknown or non-consenting speaker stops the run by default (optional setting: exclude them as "[non-participant]"). Remove `--consent-confirmed` and its footer note; the report says which people a lens skipped and why.

*Done when:* tests cover consent present, missing, withdrawn and partial (per lens), and nothing reaches the model for a person without consent.

*As built (2026-10-24):* the "exclude" setting was not built. A lens runs only when every speaker has its scope, and a speaker without `group` consent stops the run. Exclusion is a possible later item in `docs/plan.md`, because blanking out a speaker makes everyone else's analysis less accurate.

### Step 6 — Persist results
> Plan mode. Store each analysed session: `session`, `session_participant`, `person_session` (talk share, turns, interruptions, Kantor act mix), `pair_session` (interruptions per ordered pair, from turn-taking) and `finding` (lens id, lens version, model id and token usage with each result, so trends stay comparable after a prompt change). No transcripts.

*Done when:* re-running the same session is idempotent, and a stored session can be read back into the numbers the report shows.

*As built (2026-10-25):* `person_session` stands in for `session_participant` (roles aren't recorded yet), the Kantor act mix is derived from `finding` rather than stored twice, and `lens_run` keeps lens version, model and tokens but no reason text. A session is keyed by its transcript file's SHA-256.

### Step 7 — Trends
> Plan mode. Add an "Across sessions" section to the report and `huddlefield trend person <name>`, computed in SQL from the stored rows. A pattern appears only when it holds across at least 3 sessions; until then it is shown as "emerging".

*Done when:* a test with four stored synthetic sessions shows the expected trend, and two sessions show only "emerging".

*As built (2026-10-25):* the numbers are read in SQL (`TrendStore`) and the pattern rules run in code (`TrendRules`); a pattern holds in the latest 3 or more consecutive sessions, and personal trends need `role_profile` consent.

### Step 8 — Close the milestone
Architecture-reviewer over the M3 commits, learning-log entry, tick `docs/plan.md` (mark M3 `(done, v0.3.0)`, move `(current)` to M4), tag `v0.3.0`, and write M4's step-by-step section.

The optional NER spike (a second redaction layer) can slot in after Step 1 if wanted.

## Milestone 4 — More lenses, parallel orchestration, synthesis

**Goal:** more than one lens per session, run in parallel and summed up by one bounded synthesis call, on sessions of any length, with the privacy gaps M3 left closed first.

Each step: short plan → your approval → tests first → build/test/format → architecture-reviewer → branch + PR with green CI.

### Step 0 — Scrub workspace names that didn't speak
> Plan mode. The redactor scrubs names of a session's speakers (and their linked names and aliases). Extend it, in code and without NER, to the names and aliases of the workspace's other people, so "Ask Dana" is redacted even when Dana wasn't in the meeting (rule 2).

*Done when:* a test shows a non-speaking workspace person's name and alias never reach the model, and ambiguous name parts still become "[person]".

### Step 1 — Record the decisions
In Claude Code: `/adr Per-lens report views declared in lens.json` (amends ADR 0005).

### Step 2 — Model handling
> Plan mode. Move model ids out of `LensLoader` into configuration, and record the model that actually answered when the server-side refusal fallback switches models.

### Step 3 — Per-lens report views
> Plan mode. Report views declared in lens.json (code table, sequence patterns); Kantor stuck-pattern detection in C#.

### Step 4 — Interaction-field lens (after Bales & Cohen's SYMLOG)
Use the `new-lens` skill; fixtures first, then a live recording (paid: ask before the run).

### Step 5 — Reply-relations lens
> Plan mode. Who builds on whom; `pair_session` gains `builds_on`, needing `pairs` consent from both people.

### Step 6 — Parallel lens calls
> Plan mode. A concurrency cap, 429/529 backoff, and a thread-safe runner factory in `AnalysisPipeline`.

### Step 7 — Chunking for long sessions
> Plan mode. Use lens.json `chunking` (validated but unused so far) with running summaries.

### Step 8 — Synthesis
> Plan mode. One bounded, schema-checked call over the validated lens outputs only (rules 1 and 3).

### Step 9 — Close the milestone
Architecture-reviewer over the M4 commits, learning-log entry, plan markers (`(done, v0.4.0)`, `(current)` to M5), tag `v0.4.0`, and M5's step section.

**Carried from M3, possible later:**
- excluding a non-consenting speaker as "[non-participant]" (accuracy cost, privacy-lawyer review)
- the NER spike (organisations, places, "Will/will")
- re-confirming consent when the template changes
- a `people delete` command
- coach flags on findings
- short interruption quotes in the report
- the even share after a withdrawal (store each session's head count, migration 0004)
- whether `session.source` (the file name, which can contain a name) is kept or replaced by a coach-chosen label

## Milestone 5 — Playbook and suggestions loop

**Goal:** turn detected patterns and trends into one or two suggestions per session that come from a reviewed playbook,
never from the model's imagination, and check at the next session whether each one helped (architecture.md,
Suggestions playbook).

Each step: short plan → your approval → tests first → build/test/format → architecture-reviewer, `/code-review`
(and `/security-review` for Privacy, Store or the pipeline) → branch + PR with green CI.

### Step 0 — Carry-overs from the M4 close
The M4 close fixed the milestone reviews' 17 findings; these were left for here:
- An ADR recording M4's changes to the lens contract (`/adr`): report views, `"findings": "replies"`, per-lens chunking
  with an all-or-nothing merge, parallel calls (ADR 0005 predates them).
- Cleanups: SynthesisLoader is the third copy of the manifest parse-and-validate step (extract it); `[Theory]` merges in
  SessionChunksTests and RedactorTests; MarkdownReport builds its label and start dictionaries four times;
  `SynthesisInput.DetectedPatterns` has no production reader.
- Latent, no shipped lens triggers them: the code table and positions would count a reply's target too for a replies
  lens with the default views; the synthesis credits an act to its finding's first participant; a group-scope-only
  lens would feed person-level summary points.
- The summary isn't told which lenses were skipped or failed.
- `ResultStore.ReplyCountsAsync` has no caller until a `trend pair` command exists.

### Step 1 — Record the decisions
In Claude Code: `/adr Playbook entries as reviewed data, trigger matching in code, and remedy selection by the model`
(format of `playbook/`, what is stored, who sees suggestions).

### Step 2 — Store detected patterns
> Plan mode. A migration (you run `/new-migration`) for detected patterns per session (detector id, utterance ids,
> people; no text), so triggers and group trends can read them; withdrawal and merge handle them like findings.

### Step 3 — Playbook entries
> Plan mode. `playbook/` as data with a schema, loaded and checked at startup: trigger, name and source, remedies with
> an audience, and a success check. Two or three entries to start (courteous compliance, serial ignoring, a quiet
> person), reviewed like a lens.

### Step 4 — Trigger matching in code
> Plan mode. Deterministic matching of stored trends and patterns against each entry's trigger; the same data always
> flags the same entries.

### Step 5 — Remedy selection
> Plan mode. One bounded, schema-checked call per match: Claude picks one or two remedy ids from the entry and explains
> why (rules 1–4); code checks every remedy id and evidence id. Stored: entry, remedy ids and evidence ids, never the
> explanation text.

### Step 6 — Next-session checks
> Plan mode. Each open suggestion's success check is evaluated on the next stored session: improved, unchanged or
> worse, shown in the report.

### Step 7 — Suggestions in the report
> Plan mode. A coach-only "Suggestions" section: the entry, the chosen remedies, the explanation and last time's
> check; nothing goes to participants (v2 option, gated on consent).

### Step 8 — Evals
Build an eval for remedy selection with `/claude-api build-eval` (paid runs: ask first).

### Step 9 — Close the milestone
In a fresh session: `/code-review xhigh` over `v0.4.0..main`, `/security-review` and architecture-reviewer, findings
fixed or answered in the close PR; learning-log entry, plan markers (`(done, v0.5.0)`, `(current)` to M6), tag
`v0.5.0`, and M6's step section.

## Milestone 6 — MCP server; Python assistant (Agent SDK)

**Goal:** let a coach ask about stored sessions from Claude Desktop or Claude Code through a small, sharply described
MCP server, and from an optional Python assistant that reaches Huddlefield only through that server (architecture.md,
Agentic assistant and MCP server).

What changes the threat model: an MCP client is a Claude app, so **everything a tool returns goes to a model**. Rule 2
therefore applies to every tool result: pseudonyms (P1, P2…) and codes only, never names, the pseudonym map, transcript
text unless the coach enables it, or a person's history without `role_profile`. Consent is checked in code per tool
call, as in `analyze` and `trend` (rule 5).

Each step: short plan → your approval → tests first → build/test/format → architecture-reviewer, `/code-review`
(and `/security-review` for Privacy, Store, the pipeline or the MCP server) → branch + PR with green CI.

### Step 0 — Carry-overs from the M5 close
- Store each session's head count (migration 0008, you run `/new-migration`) and use it for `speaking_share_vs_even`,
  so a withdrawal no longer shifts past shares and can't flip a stored check (M5 close CR6; also M3's "even share after
  a withdrawal"). Older sessions: decide in the plan between the live count and null.
- `SuggestionStep`'s "already checked" guard can't be reached with the shipped entries since a match must end at the
  current session; keep it (it's free) unless a later trigger shape makes it reachable, then add the CLI test.
- `RemedySelection.BuildInput` cites a detector's patterns from every completed lens, while `PlaybookMatcher` counts
  one finder lens; align them before a second lens opts into a detector (latent: only `action-modes` has detectors).

### Step 1 — Record the decisions
In Claude Code: `/adr MCP server: tool surface, what a tool may return, and consent per call` (stdio only for now;
pseudonyms or names in results; whether the coach's Claude app may see the pseudonym map — rule 2 says no; which tools
are paid; structured errors; the assistant's `PreToolUse` hook).

### Step 2 — `Huddlefield.Mcp` skeleton
> Plan mode. A new project on the official MCP C# SDK (check the package as CLAUDE.md asks), started as
> `huddlefield mcp --team <name> [--db <path>]` over stdio. One tool, `list_sessions` (date filter), returning ids, dates
> and counts only. Tests drive the server in process; CI smoke test: initialize and list tools.

### Step 3 — Read tools
> Plan mode. `get_session_metrics` (the deterministic metrics, pseudonymized), `get_findings` (stored findings by session,
> lens or person, with utterance ids, no text), `compare_sessions` (one metric over sessions; needs `role_profile` per
> person). Consent and workspace checks in code on every call; structured errors with a category and a retryable flag;
> each description says when not to use the tool.

### Step 4 — Resources and prompts
> Plan mode. The lens catalogue as resources (`lens://<id>`: what each code means, from `lens.json` and `prompt.md`),
> the playbook entries likewise, and a "prepare a debrief for this session" prompt.

### Step 5 — Claude Desktop and Claude Code setup
> Plan mode. `.mcp.json` for this repo and a documented Claude Desktop config, each denying the store's folder to the
> client's file tools (ADR 0013); a try-out on synthetic sessions only;
> tool descriptions tuned from what the try-out shows (no paid tool yet).

### Step 6 — Python assistant skeleton
> Plan mode. `assistant/` (Python 3.12, Claude Agent SDK): connects to `huddlefield mcp` and is allowed only its tools
> (built-in file and shell tools off), a `PreToolUse` hook that blocks raw transcript text unless the coach enabled it,
> pytest with a stubbed MCP server, and a CI job. Nothing in `src/` depends on it.

### Step 7 — Subagents
> Plan mode. A "researcher" subagent pulls findings and trends, a "writer" drafts the debrief from its summary; each in
> its own context. A recorded run for tests; one live try-out (paid, ask first).

### Step 8 — Close the milestone
In a fresh session: `/code-review xhigh` over `v0.5.0..main`, `/security-review` and architecture-reviewer, findings
fixed or answered in the close PR; learning-log entry, plan markers (`(done, v0.6.0)`, `(current)` to M7), tag
`v0.6.0`, and M7's step section.

## Milestone 7 — Claude Code in CI (review workflow), eval gate

**Goal:** Claude Code reviews pull requests headless and read-only, a weekly eval gate runs the paid live checks against
committed baselines, and a tag builds a release, each with the narrowest permissions and secrets that work.

What changes the threat model: CI runs on GitHub's machines with a repo token and an API key. A PR's diff is
untrusted input to a model that holds those, so the review job gets no write tools, no shell beyond read-only
commands, a cost cap, and never runs on PRs from forks. CI never sees a real store or transcript: only fixtures and
synthetic samples, as today. Paid jobs (review, evals) need the user's approval before they are first enabled,
and each has a monthly cost estimate in its ADR.

Each step: short plan → your approval → tests first where code changes → build/test/format → architecture-reviewer,
`/code-review` (and `/security-review` for workflows, secrets or Store changes) → branch + PR with green CI.

### Step 0 — Carry-overs from the M6 close
- Consent template v2 (the Todo under M6): stored numbers and codes, pseudonymized, reach the coach's Claude app, and a
  withdrawal can't recall what the app already received; v1 stays unchanged.
- C4/C12: a speaker withdrawn before migration 0008 with zero words. Put the backfill workaround in the Store, or drop
  it with a note; decide in the plan.
- C11: store the counted lens with a group suggestion (migration, you run `/new-migration`).
- `lens_run` stores the consent scope it ran under, and `get_findings` checks it (ADR 0013, Step 3b amendment), before
  any lens's scope changes.

### Step 1 — Record the decisions
In Claude Code: `/adr Claude Code in CI: what runs headless, permissions, secrets and cost caps` (which events trigger
a review; fork PRs; `--allowedTools` and `--permission-mode`; key in a repo secret or OIDC to a cloud provider; monthly
cap; what a failed eval blocks). Recorded as ADR 0014.

### Step 2 — Review workflow
> Plan mode. `.github/workflows/claude-review.yml`: on a PR from this repo (not forks), `claude -p` with a read-only
> tool set (`Read`, `Grep`, `Glob`; the diff precomputed to a file, no `Bash`) and the repo's review instructions (CLAUDE.md rules 1–7, architecture-reviewer's checklist); posts one
> comment; per ADR 0014 a `review` job (key, `contents: read`) and a keyless `post` job (`pull-requests: write`);
> turn and cost caps. A CI test checks the workflow keeps those limits, as `.claude/settings.json` is checked today.

### Step 3 — Eval gate
> Plan mode. A workflow (weekly, `workflow_dispatch`, and pushes to `main` touching lenses, playbook, synthesis or the
> selection eval; ADR 0014) runs the live lens tests and the remedy-selection eval against
> `evals/selection/baseline.json`; it fails when a score drops past a set margin and opens or updates an issue. Paid:
> estimate the monthly cost and ask before enabling the schedule; manual `workflow_dispatch` first.

Done as a local gate instead (2026-11-17; ADR 0014, Step 3 amendment): `scripts/eval-gate.ps1`, the committed
`evals/gate/last.json` and a `v*` tag check in `.githooks/pre-push`. The workflow above is a todo in `docs/plan.md`.

### Step 4 — Release workflow
> Plan mode. On a `v*` tag: refuse unless `dotnet run --project evals/Huddlefield.Evals -- gate-check` passes (free), then build, test, pack the `huddlefield` dotnet tool, attach it to a GitHub release with notes
> from `docs/plan.md` and the learning log. No publish to nuget.org yet (decide in the plan).

### Step 5 — Scoped permissions and OIDC
> Plan mode. Every workflow gets explicit least `permissions:`; actions pinned by commit SHA; secrets reachable only by
> the jobs that need them (environments); OIDC where a provider supports it instead of a long-lived key. An audit
> table of every secret, who reads it and why.

### Step 6 — Close the milestone
In a fresh session: `/code-review xhigh` over `v0.6.0..main`, `/security-review` and architecture-reviewer, findings
fixed or answered in the close PR; learning-log entry, plan markers (`(done, v0.7.0)`), tag `v0.7.0`.

## Milestones 3 to 7 (overview)

Each gets its own step-by-step section, written when the previous milestone closes, so it reflects what you've learned. M3's to M7's are above.

| Milestone | Delivers | New Claude skills practised | Exam domain |
| --- | --- | --- | --- |
| M3 Store, people and trends | SQLite store, person and alias identity resolution, consent records, per-person and per-pair metrics across sessions; add the CLI consent check (rule 5) to `Huddlefield.Cli.Tests` (created in M2 Step 8), replacing the `--consent-confirmed` stopgap | Nested CLAUDE.md for the data layer; a migration skill | Context management |
| M4 More lenses and synthesis | Interaction-field and reply-relations lenses, parallel lens calls, synthesis over lens outputs, long-session chunking | Message Batches API; chunk summaries; model tiers per lens | Agentic architecture, context management |
| M5 Playbook and suggestions | `playbook/*.json` (ADR 0012), trigger matching in code, Claude picks remedies, next-session checks | Constrained selection prompts; evals with `/claude-api build-eval` | Prompt engineering |
| M6 MCP server and assistant | `Huddlefield.Mcp` (stdio), used from Claude Desktop; Python assistant on the Agent SDK with hooks and subagents | Tool naming and descriptions, structured errors, `.mcp.json` | Tool design and MCP, agentic architecture |
| M7 Claude Code in CI | `claude-review.yml` (headless `-p`, read-only), live eval gate, release workflow | GitHub Actions with Claude Code, scoped permissions, OIDC | Claude Code configuration |

By the end of M7 you'll have built something real in every exam domain.

## Notes and risks

- **.NET 10, not .NET 8.** .NET 8 support ends in November 2026, so the starter kit targets .NET 10 LTS.
- **Windows 10.** Microsoft's mainstream support for Windows 10 ended in October 2025. It still works for this project. Native Windows doesn't support Claude Code's command sandboxing; that's available in WSL 2 if you want it later.
- **Untested scripts.** `setup-dev.ps1` and both hooks were reviewed by hand but not run before handoff. Phase 0b and 0d test them; fix anything with Claude Code.
- **API spend.** Set a monthly limit on the Console key. Contract tests use recorded responses, so normal development costs almost nothing; only live smoke tests and evals spend.
- **Real data.** Use only synthetic transcripts until M3's consent records exist. Never commit a real transcript, even to a private repo.
- **Version drift.** Claude Code and the Anthropic SDK change often. When something in this plan doesn't match what you see, trust the current docs and update the plan; ask Claude Code to check its own docs with the `claude-code-guide` agent.

**Sources:** [Claude Code setup](https://code.claude.com/docs/en/setup) · [Claude Code skills](https://code.claude.com/docs/en/skills) · [Claude C# SDK](https://platform.claude.com/docs/en/api/sdks/csharp)
