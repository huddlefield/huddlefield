# Learning log

What Claude got wrong, and the configuration that prevents it next time. Most entries should end
as a CLAUDE.md line, a skill change, a hook or a setting.

## M1 — Walking skeleton (closed 2026-10-16, v0.1.0)

| # | What happened | Root cause | Prevention | Status |
|---|---|---|---|---|
| 1 | Format check failed right after `/scaffold-solution` (`CHARSET`) | `dotnet new` templates and MSBuild write a UTF-8 BOM; `.editorconfig` says `utf-8` (no BOM) | Strip BOMs right after any `dotnet new`; CI format check catches `.cs` files | Done (files fixed; habit applied when creating `Huddlefield.Reports`) |
| 2 | Build failed on `Method_Condition` test names (CA1707), later on inline expected arrays (CA1861) | `latest-recommended` analyzers apply library rules to test code | `[tests/**.cs]` section in `.editorconfig` turns both off for tests only | Done |
| 3 | A scripted csproj edit turned `samples\team-sync.vtt` into `samples<TAB>eam-sync.vtt` | `\t` inside a non-raw Python string became a tab | Edit Windows paths with the Edit tool, or raw strings, never escaped strings in scripts | Done (Claude memory note) |
| 4 | Claude said CI was "still in progress" when both runs had already passed | Reported from an expected notification instead of checking | CLAUDE.md: report CI/build state only from a check run in the same turn | Done |
| 5 | Report showed the utterance id `(u0004)`, which means nothing to a coach | Mixed machine evidence IDs into a human report | architecture.md: Markdown report cites timestamps; IDs only in `report.json` | Done |
| 6 | Verify snapshots could break across OSes (BOM, CRLF) | Verify's file conventions not configured | Verify's recommended `.editorconfig` and `.gitattributes` settings | Done |
| 7 | GitHub would not enforce branch protection on the private repo | Rulesets need a paid plan for private repos | Local guard: `.githooks/pre-push`, Claude deny rules, CLAUDE.md PR rule | Done |

**Patterns worth keeping:** tests seen failing before implementation; hand-calculated expected
values checked by the user; the architecture-reviewer subagent on every staged diff; naming the
tradeoff and letting the user choose (CLI tests → CI smoke test instead).

## M2 — First Claude lens (closed 2026-10-20, v0.2.0)

| # | What happened | Root cause | Prevention | Status |
|---|---|---|---|---|
| 1 | Claude recommended Microsoft.Recognizers.Text; it pulled a vulnerable build tool and turned out to be deprecated (Bot Framework retirement) | Checked release date and licence, not NuGet deprecation status or the dependency tree | Before adding a package: check deprecation (`dotnet list package --deprecated`), vulnerabilities and transitive dependencies, and report them in the proposal | Done (swapped for libphonenumber-csharp before merge) |
| 2 | M1 closed with `(current)` still on its heading in `docs/plan.md`; the user had to point it out | Closing steps named ticking items, not moving the marker; CLAUDE.md defined "current" as the first milestone with open items, which M0 still has | CLAUDE.md and implementation-plan Step 9: mark the milestone `(done, vX.Y.Z)` and move `(current)` in the closing PR | Done |
| 3 | The xunit.v3 migration plan named versions that did not build (Verify 33's SponsorCheck, xunit.v3 4.x needing Microsoft.Testing.Platform under VSTest) | Read nuspec dependencies, never built them | Build a throwaway probe project with the proposed versions before putting them in a plan | Done (xunit.v3.mtp-off 4.0.2, Verify.XunitV3 32.0.1) |
| 4 | A recap said "plan below", but the M2 Step 2 plan was never shown; the user approved part of it unseen | The plan was written into the next-step recap, not the message | Put the full plan in the message text before asking for approval; the recap only summarises | Done (habit) |
| 5 | Claude recommended NJsonSchema without saying it pulls in Newtonsoft.Json; the user rejected it | Reported deprecation and vulnerability results, not what the package drags in | Name the main transitive dependencies in every package proposal | Done (own JsonSchemaValidator) |
| 6 | Claude recommended YamlDotNet, then reversed to `lens.json` once the user asked for pros and cons | Recommended before weighing the no-dependency option | When a no-dependency option exists, lay out pros and cons before recommending | Done (lens.json, ADR 0005 update) |
| 7 | A question in Step 4b called the 64-second sample "90 seconds" | Stated a fact from memory instead of the repo | Check a fact in the repo before putting it in a question | Done (habit) |
| 8 | One combined commit + push + PR command was lost when its approval prompt closed | Several approval-gated steps in one command | Run commit, push and PR as separate commands | Done (habit) |

**Patterns worth keeping:** an offline spike (stub HTTP handler) before any paid call; asking before
every live run and showing the exact request and cost first; showing a new snapshot before accepting
it; proving a test can fail by breaking its input once; the architecture-reviewer on every PR and over
the whole milestone; synthetic data only, and only under `samples/` and lens fixtures.

## M3 — Store, people and trends (closed 2026-10-25, v0.3.0)

| # | What happened | Root cause | Prevention | Status |
|---|---|---|---|---|
| 1 | Step 4b's decisions showed only the recommended options; the user asked where the alternatives were | Alternatives were folded into one sentence per decision | Each decision in a plan is a table: every option with its gain and cost | Done (CLAUDE.md line) |
| 2 | Step 3 put "real names given with `--name` aren't redacted" out of scope; the reviewer flagged it as a rule-2 gap | A do-not-break rule treated as a scope question | A gap in rules 1–7 is never "out of scope": fix it in the step or ask | Done (CLAUDE.md line) |
| 3 | Step 6 stored a skipped lens's reason, which named people, and withdrawal didn't remove it (reviewer must-fix) | A free-text column added without asking what it can hold | Never store free text built from names or produced by a model; store codes | Done (column dropped; Store CLAUDE.md line) |
| 4 | Step 5's plan would have let one withdrawal block the whole team; the user spotted it | The plan didn't say who a blocking rule affects | For a rule that blocks a run, say who else it blocks | Done (CLAUDE.md line) |
| 5 | Step 5's CI smoke test failed: `analyze` now needs a workspace and `ci.yml` wasn't updated | Changed CLI behaviour without searching for its other callers | Update the CI smoke test in the same PR as a CLI behaviour change | Done (CLAUDE.md line) |
| 6 | `/new-migration` and `/adr` didn't load in the session; the skills were followed by hand | The session's skill list missed the project's user-only skills | Follow a user-only skill by hand only after the user says so, and say so in the PR | Done (habit) |
| 7 | Python edit scripts in bash heredocs broke repeatedly (quoting; `\n` became a real line break) | Heredoc quoting and escape handling | Write scripts with the Write tool and run them | Done (memory note) |
| 8 | Consent tests used dates after "today", so the future-date check rejected them | Hard-coded dates assumed a later "now" | Test dates in the past, or derived from today | Done |
| 9 | A temporary worktree under the deep scratch folder failed to load native SQLite ("filename too long") | Windows' 260-character path limit | Make temporary worktrees on a short path | Done (habit) |
| 10 | Per-PR reviews missed that a lens without a `code` enum could store model text, that a run in flight could re-store a withdrawn person, and that a merge could revive consent; the whole-milestone review caught all three | Each PR was reviewed alone, not the rules end to end | Keep the whole-milestone review before every tag; fix its must- and should-fixes in the close-out PR | Done (fixed in the close-out) |

**Patterns worth keeping:** the user's real-world questions (a withdrawal mid-run, "the whole group would suffer",
"isn't excluding just incorrect?") changed the design, so ask them before building; the architecture review on
every PR caught real rule-2 issues three times; reading a snapshot diff before accepting it caught "No findings"
caused by test data; checking the first commit on its own before pushing; decision tables.

## M4 — More lenses, parallel orchestration, synthesis (closed 2026-10-28, v0.4.0)

| # | What happened | Root cause | Prevention | Status |
|---|---|---|---|---|
| 1 | Step 6's tests named Anthropic SDK exception types; the boundary hook only fired when Step 7 edited the file again | The hook checks a file when it is edited, and no review looked at test projects for SDK references | Reach SDK errors through the real client and a stub HTTP handler (`StubApiHandler`); reviewers check tests too | Done (Step 7) |
| 2 | Step 6 first treated every API error as "retry later" (exit 2), including a rejected key or a request too long | Retryable and permanent failures were one status | `CanRetry` on a failed lens; exit 2 only when every failure can be retried | Done |
| 3 | Step 7's `<context>` block contradicted every prompt's "use only ids in the transcript" rule | User-turn structure changed without re-reading the prompts' rules about the input | When the user turn changes, re-read each prompt.md rule about it; context lines now sit in `<transcript>`, marked `(context)` | Done |
| 4 | Chunk merges first let a chunk code another chunk's utterance, and the summary's first checks didn't tie cited moments to the people named | A check covered the first evidence id only | Check every id a model cites against what it was sent and who it names | Done |
| 5 | Concurrency tests passed for the wrong reason or failed: a fake that answers at once finishes before the other calls start | Synchronous fakes don't exercise overlap | In concurrency tests, make the event under test asynchronous (a short delay) and assert what was in flight | Done |
| 6 | Status tests waited through the SDK's real backoff (22 s for the Llm tests) | `retry-after-ms: 0` didn't skip the SDK's backoff | An internal `maxRetries` seam on `ChatClientFactory.Create`; one test still checks the real retries | Done |
| 7 | `/new-migration` and `/adr` were typed inside a code block, or not loaded in the session | Slash commands only run as the first characters of a message | Give the command on its own line without backticks; follow a user-only skill by hand only after the user invokes it | Done (habit) |
| 8 | The session moved from the desktop app to the terminal mid-milestone; the terminal couldn't scroll back to a plan | Long plans live only in chat scrollback | Offer the plan as a file when it is long (`Ctrl+O` shows the transcript) | Done (habit) |
| 9 | The whole-milestone `/code-review max` found 17 bugs that every per-step review had passed: an inconclusive re-run wiping a stored completed run, a detector missing ignored moves, position counts sent where net shares were promised, "Speaker 2" aliases turning the word "Speaker" into a pseudonym | Each PR was reviewed alone; bugs lived where steps meet (chunking x store, synthesis x privacy, prompt x input) | Keep `/code-review max` over the whole milestone before every tag (CLAUDE.md); fix its findings in the close PR | Done (fixed in the close-out) |

**Patterns worth keeping:** researching the input before picking a number (meeting corpora set 150 utterances a
chunk from the output limit, not the context window); asking "is it fine as is?" about review routines led to
`/code-review` per PR and `/code-review max` at the close; per-step code reviews found real bugs in every step of
M4 (retry classes, prompt conflicts, cross-chunk double counting, uncited people); keeping optional features (the
summary) from ever costing the paid lens results.

## M5 — Playbook and suggestions loop (closed 2026-11-09, v0.5.0)

| # | What happened | Root cause | Prevention | Status |
|---|---|---|---|---|
| 1 | The whole-milestone `/code-review xhigh` found 10 bugs every per-step review had passed: an older meeting analysed late matched a streak of later meetings, a one-off `--model` run closed open checks for good, a group suggestion cited patterns the matcher hadn't counted, a re-run paid for a call the store then refused, one broken lens folder turned matching off | Each step was reviewed alone; the bugs lived where steps meet (matcher × checks, matcher × selection, selection × store) | Keep the whole-milestone review before every tag; when a step reads another step's output, test the two together with the other step's own rule (the matcher's consent predicate is now passed to the selection) | Done (fixed in the close-out) |
| 2 | A guard added in the close PR (no call for an already-checked meeting) became unreachable once the streak fix landed, and its CLI test couldn't be written | Two fixes for one path were planned separately | After fixing a path, re-check whether the other fixes on it still have a way in; say so in the PR instead of forcing a test | Answered (kept, store-tested; M6 Step 0 note) |
| 3 | `speaking_share_vs_even` multiplies a stored share by a live head count, so a withdrawal shifts past values and can flip a stored check | M3's "head count" carry-over was left open while M5 built checks on it | When a step builds on a value, check the carry-over list for open items about it | Carried (M6 Step 0, migration 0008) |
| 4 | Python edit scripts in bash heredocs failed again in the close session (an anchor with `\n` didn't match) | The M3 lesson (memory note) was skipped under time pressure | Use the Write tool for scripts or the Edit tool for anchors with escapes | Done (habit; memory note stands) |
| 5 | The remedy-selection eval showed the model never picks the team remedy `rotate-the-observer` and leans to facilitator remedies (fit 50 % ± 20) | Prompt and evidence cap, not code | A hillclimb with the committed baseline before changing the prompt | Carried (plan "possible later") |

**Patterns worth keeping:** triggers in code and remedies from a reviewed list kept every model answer checkable
(remedy ids, evidence ids, pseudonyms); storing ids only, never explanations, made withdrawal and merge simple; an
Opus judge calibrated on hand-written checks before the baseline; the free `null` and oracle baselines bounded what a
score means; decision tables at the close let the user pick 1a, 2a, 3b, 4a in one line.

## M6 — MCP server; Python assistant (closed 2026-11-16, v0.6.0)

| # | What happened | Root cause | Prevention | Status |
|---|---|---|---|---|
| 1 | The whole-milestone `/code-review xhigh` found that tied anonymous labels were ordered by person id, so two people with equal numbers or the same first utterance came out in the same order in every meeting and could be linked | Two tools from different steps (3 and 3b) hid people with different rules; each step's tests checked one meeting | Order ties by a per-meeting key (`AnonymousOrder`); a test over several meetings checks both orders occur | Done (close PR) |
| 2 | A docstring said "the server doesn't get the key by name", but the SDK's CLI got the key as `ANTHROPIC_API_KEY` and passed it on to the MCP server, and the startup check passed the whole environment | A claim about another process's environment was written, not tested | Test what a child process receives with a stub that refuses to start when it sees a key; a free check showed the SDK applies a server's `env` | Done (close PR) |
| 3 | Optional `get_findings` arguments sent as JSON `null` failed as invalid input; same-day meetings came out in a different order in `list_sessions` and `get_findings` | Each tool parsed and ordered on its own; the date filter and the pseudonym format had three copies | One `Arguments.Given`, one `SqlCommands.HeldOnFilter`, one `PseudonymText.Of`; same-day order tested | Done (close PR) |
| 4 | Nothing stopped `Huddlefield.Mcp` from referencing Llm or Anthropic; only the architecture review read the csproj | A rule held by review only | `ServerReferencesTests` pins the project and assembly references | Done (close PR) |
| 5 | The Step 7 live init showed Claude Code's auto memory on despite `setting_sources=[]` | The SDK default loads more than the settings list says | Read the live init message once per new SDK option set; switch features off explicitly | Done (Step 7) |
| 6 | Migration 0008's backfill for a speaker withdrawn with zero words is handled in the MCP tool, not the Store | The edge case was found after the migration was on `main` | Carry to M7 Step 0: one place or a documented drop | Carried |

**Patterns worth keeping:** a stub stdio server made the assistant testable without a model, and the same stub
answered the key question for free; consent checked per call with one answer for unknown and refused kept every tool
from leaking existence; the headless `claude -p` try-out on synthetic data tuned descriptions before any real use;
per-step reviews again missed what lives between steps, so the whole-milestone review stays before every tag.

## M7 — Claude Code in CI (review workflow), eval gate (closed 2026-11-18, v0.7.0)

| # | What happened | Root cause | Prevention | Status |
|---|---|---|---|---|
| 1 | The whole-milestone `/code-review xhigh` found five ways past `scripts/check-workflows.ps1`: `on: [pull_request_target]`, `${{ }}` on a `#` line inside `run: \|`, a permission line or job key with a trailing comment, and `actions/github-script` | A text check over YAML was tested only with the forms our workflows happen to use; lines it couldn't read were skipped, not failed | Test each way of writing the forbidden thing (key, list, scalar, comment), and fail closed on any line the check can't read | Done (close PR) |
| 2 | Nothing could be tagged: `evals/gate/last.json` didn't exist, because the gate built in Step 3 had never run end to end | The paid first run was deferred to the close, so the gate's own tests were the only proof it worked | When a step adds a paid gate, plan its first real run in that step or name it as the close's first task | Done (first run passed, $1.33) |
| 3 | `eval-gate.ps1` ran the paid live lens tests before the free baseline and clean-tree checks, so a refusal came after paying | Checks were written where the code needed them, not ordered by cost | In any paid script, run every free refusal first (`gate --preflight`) | Done (close PR) |
| 4 | A close-review fix for the comment's byte cut (decode with `python3`) broke the review limit check, which bans interpreters in the `post` job; the real impact was one `�` (gh's JSON encoding replaces invalid UTF-8) | The fix was written before the finding's failure scenario was checked against the tool | Check a finding's claimed failure against the real tool before fixing it; a guard that blocks the fix is a hint | Answered (no change) |
| 5 | A check script in the repo guards workflows, but the same PR can edit both; the repository settings and the review environment's rule that close this were left open | Server-side settings sit outside the PR flow and were deferred to "after merge" | Settings approved at the close and set right after its merge; the environment rule is a precondition of enabling the review | Carried (plan, Step 5 and Step 2 todos) |
| 6 | The gate's hash covers prompt files, not the code in `src/` that builds, redacts and checks them, so a change there passed `gate-check` silently | The hash was scoped to what changes often, without saying what it leaves out at check time | `gate-check` warns when Llm, Core or Privacy code changed since the gate's commit (ADR 0014) | Done (close PR) |

**Patterns worth keeping:** OIDC federation instead of a stored key left CI with no secret at all; splitting the
keyed review job from the keyless `post` job kept the write token away from model output; "loosened copies must fail"
tests made every limit check provable; a local `pre-push` hook plus the same check in `release.yml` made the gate hard
to skip without CI cost; deciding to keep the review and the gate local (dormant workflow, no key) kept M7 free to run.
