# Huddlefield implementation plan (working checklist)

Claude: work only on the milestone marked (current). Tick items as they are done and verified.
Full plan with explanations and prompts: docs/implementation-plan.md.

## M0 — Workspace (done when Claude Code runs in this repo with these settings)
- [ ] Dev tools installed (`scripts/setup-dev.ps1`)
- [ ] Repo created on GitHub, starter kit committed
- [ ] `claude` started in repo; `/memory`, `/permissions`, `/hooks`, `/agents`, `/skills` reviewed

## M1 — Walking skeleton, no AI (done, v0.1.0)
- [x] `/scaffold-solution`
- [x] `Session`, `Participant`, `Utterance` records in Core
- [x] `VttAdapter` in Ingest parses `samples/team-sync.vtt` (speakers, timings, text)
- [x] Turn-taking metrics in Core: talk share, turns, interruptions (overlap), questions
- [x] CLI: `huddlefield analyze <file.vtt> --team <name>` prints a Markdown metrics report
- [x] Unit tests for adapter and metrics; snapshot test for report
- [x] GitHub Actions `ci.yml`: build, test, format check on PR
- [x] ADR 0003: normalized Session schema

## M2 — First Claude lens (done, v0.2.0)
- [x] ADR 0004: structured outputs instead of forced `tool_choice`; architecture + lens-authoring updated
- [x] Privacy: `RedactedSession`, pseudonyms, names in text, emails/phones redacted; map stays in memory
- [x] Llm: `IChatClient` via Anthropic SDK; structured output; schema + evidence validation; retry once
- [x] Lens contract (`LensDefinition`, ADR 0005) + pipeline orchestrator in Core
- [x] Kantor lens (`/new-lens kantor "Kantor Four-Player Model"`): four action modes, `role_profile` consent, synthetic fixture
- [x] Contract test with recorded response; live smoke test behind `HUDDLEFIELD_LIVE_TESTS=1` (Kantor recorded live, 100% agreement)
- [x] Prompt caching verified across two runs (2,317 of 2,680 input tokens read from cache on call 2)
- [x] CLI `--lens kantor`, Kantor section in report, first `AnalyzeCommand` tests (`--consent-confirmed` required until M3)
  - [x] Lens loader checks every selected lens (schema contract, effort) before any lens runs, so a bad lens fails before paid calls (`LensLoader`, `lens.json`)
- Moved to M3: optional local NER spike
- Risks from the M1 close review (address while doing the items above):
  - [x] `RedactedSession` type with a required pseudonym ✓ (Step 1); the only input the Llm project accepts; test that no name reaches a built request (rule 2) → Step 2
  - [x] Treat `AdapterWarnings` as sensitive (they hold names and raw text); never model input
  - [x] Redact names spoken inside utterance text, not only speaker labels
  - [x] Evidence check: drop findings citing unknown utterance IDs (rule 3)
  - [x] Pipeline orchestrator in Core so the order is fixed in one place (rule 1); keep `AnalyzeCommand` thin
  - [x] First `AnalyzeCommand` test when M2 changes it (`tests/Huddlefield.Cli.Tests`)

## M3 — Store, people and trends (done, v0.3.0)
Full plan with prompts: docs/implementation-plan.md, Milestone 3.
- [x] Step 0: ADRs (local SQLite store in `Huddlefield.Store`; stable workspace pseudonyms and identity resolution); nested data-layer CLAUDE.md; `new-migration` skill (user-only); migration guard (hook + CI)
- [x] Step 1: hardening from the M2 close review
  - [x] Tie participants to people by id, not `DisplayLabel`: the report and `Reidentify` match by label, so two people with the same label merge
  - [x] Escape "P1"-like text and `</transcript>` in real transcripts; add prompt-injection tests (`P#1`; `&lt;` `&gt;` `&amp;`; no line breaks)
  - [x] Check that a finding's participant is the speaker of its first evidence utterance (the speaker must be among its participants)
  - [x] End-to-end test across projects: fake chat client + `PrivacyRedactor` + pipeline, asserting no name or map entry is in the captured request
  - [x] Rule 4 in code: a cheap check that flags personality or diagnosis words in `rationale` (`FindingWording`; such findings are dropped and counted)
- [x] Step 2: `Huddlefield.Store` with migrations; `workspace`, `person`, `person_alias`; `huddlefield workspace init`
- [x] Step 3: identity resolution in code + coach (rule 6); `huddlefield people list / link / new / merge`; stable workspace pseudonyms
  - [x] Decide `Participant.Pseudonym`: it carries the stable workspace pseudonym into redaction (ADR from Step 0)
- [x] Step 4a: consent records (append-only, newest counts); `huddlefield consent new / record / verbal / withdraw / list`
- [x] Step 4b: coach attestation for a team (`huddlefield consent attest`), one `coach-attested` record per named member; ADR 0008 first (see architecture.md, Consent)
- [x] Step 5: consent check inside `AnalysisPipeline` before redaction, per person and per lens `consent_scope` (read into `LensDefinition`); covers turn-taking too; then remove `--consent-confirmed` and its footer note (rule 5)
  - [ ] Possible later, only if coaches need it: exclude a non-consenting speaker as "[non-participant]" (masked text, no findings about them) instead of skipping the lens or stopping the run. Cost: the analysis of everyone else gets less accurate, the lens prompts must learn the placeholder (new lens versions), and the fact and timing of their speech still reach the model (privacy-lawyer review)
- [x] Step 6: persist `session`, `person_session` (stands in for `session_participant`), `pair_session`, `lens_run`, `finding`
  - [x] Store schema keeps `LensUsage`, lens `version` and model id with each result, so trends stay comparable after a prompt change
  - [x] Moved to M4 Step 2: record the model that actually answered when the refusal fallback switches models
- [x] Step 7: trends in SQL; "Across sessions" report section; `huddlefield trend person`; "emerging" until 3 sessions
- [x] Step 8: close M3 (review, learning log, plan markers, `v0.3.0`, M4 step plan)
- [ ] Optional (moved to M4): local NER spike (Catalyst vs ONNX + BERT) as a second redaction layer for non-participant names, organisations, places and Will/will; rules stay the first layer (moved from M2; can slot in after Step 1)

## M4 — More lenses, parallel orchestration, synthesis (done, v0.4.0)
- [x] Step 0: scrub names and aliases of workspace people who didn't speak (rule 2; code, no NER)
- [x] Step 1: ADR 0009 for per-lens report views and pattern detectors (amends ADR 0005)
- [x] Step 2: model ids into `lenses/models.json`; `analyze --model <name>` per run; `lens_run.answered_model` (migration 0004) records the model that answered after a refusal fallback; trends compare act mixes only within one lens version and answering model
- [x] Step 3: per-lens report views declared in lens.json (`code_table`, `finding_list`, `sequence_patterns` with act transitions); Kantor stuck-pattern detectors in C# (courteous compliance, point-counterpoint, serial ignoring, disabled bystander), report only. `position_plot` and `reply_matrix` come with their lenses (Steps 4–5)
- [x] Step 4: interaction-field lens, after Bales & Cohen's SYMLOG (`new-lens`; live recording is paid, ask first)
  - [x] Step 4a: lens folder, fixture and contract test (recorded live, 90% per dimension); direction per act (27 codes), fixture agreement scored per dimension; renamed from `symlog` (source named in the citation only)
  - [x] Step 4b: `position_plot` view: each person's U–D, P–N, F–B position from coded acts (ADR 0009); net share per dimension, every act counts once; under 5 acts tentative and left out of the Mermaid chart; not stored (recomputed from findings)
- [x] Step 5: reply-relations lens; reply counts per ordered pair (needs `pairs` consent from both)
  - [x] Step 5a: codes builds_on, agrees, challenges, dismisses, ignores (after adjacency pairs and Mercer's exploratory talk); `"findings": "replies"` checks each reply's target in code (rule 3); `reply_matrix` view with unanswered questions; report only
  - [x] Step 5b: migration 0005 (you run `/new-migration`): `finding_participant.participant_index` keeps each participant's place (0 replier, 1 target; NULL before 0005), so reply counts per ordered pair and code are read from stored findings; codes stay lens data, no `pair_session` rebuild. Store only; person trends still leave replies out
  - [ ] Possible later (from 5b, B2): `huddlefield trend pair <A> <B>` (needs wording and a CI smoke-test change; must check both people's current `pairs` consent in code before showing `ReplyCountsAsync` counts)
  - [ ] Possible later (from 5b, C2): a person's own reply mix in their trend; replies are gathered under `pairs` consent, so this needs a consent decision first
  - [ ] Todo (from the 5a code review): reword the fixture lines that mirror prompt.md's example (u0005 "Pricing isn't our problem…" against "The demo isn't our problem…"), so agreement doesn't partly measure copying; needs a paid re-recording (ask first)
  - [ ] Possible later: Mercer's kinds of talk (cumulative, disputational, exploratory) as group-level detectors in code over the reply sequence
- [x] Step 6: parallel lens calls in `AnalysisPipeline` (cap 4, one runner, results in lens order); 429/529 backoff by the SDK (`MaxRetries` 3, 10 minutes per attempt, raised from 5 in the M4 close); a call that still fails is `LensStatus.Failed`: reported, not stored (the earlier run stays); `analyze` exits 2 when a later run can help, 1 when something must be fixed first
  - [ ] Possible later (from Step 6): `analyze --parallel <n>` or a cap per model, if a coach's rate limit needs it; own retry policy (Polly) if runs fail under load
- [x] Step 7: chunking for long sessions: `chunking.max_utterances` (150) or `max_tokens`, whichever first; overlap as `(context)` lines read but not coded (checked in code, as are ids a chunk wasn't sent); chunks merged all or nothing per lens, then checked against the whole session; no running summary
  - [ ] Possible later (from Step 7): measure 150 on a long synthetic or real meeting (paid); a running "session so far" summary per chunk (C2: chunks in order, an extra Haiku call each); merge a speaker's consecutive VTT cues or leave out backchannels, to code fewer, fuller utterances (changes what is coded: a lens version and fixtures)
- [x] Step 8: synthesis over validated lens outputs (ADR 0010): one call when 2+ lenses completed; bounded pseudonymized input (full counts, positions, reply pairs, patterns, sampled findings); 1–5 cited observations checked in code; names restored afterwards; `synthesis/` folder; report only, never stored
  - [ ] Possible later (from Step 8): record the summary live once on a fixture (paid, ask first); store a summary's pattern ids and evidence (no text) if trends need them
- [x] Step 9: close M4 (review, learning log, plan markers, `v0.4.0`, M5 step plan); before the tag, `/code-review max` over `v0.3.0..main` plus `/security-review` and architecture-reviewer, findings fixed or answered in the close PR (`/code-review ultra` only if you choose to, billed)
- [ ] Todo, waiting (moved from Step 2b on 2026-10-26): run one lens on several catalog models in one run, store each result and compare them (agreement per model pair). A new ADR first; needs a migration for the `lens_run` key (one run per lens per model) and costs one call per model (paid, ask first)
  - [ ] Possible later (2c): non-Anthropic providers in the catalog. Needs consent template v2 naming the provider, a privacy review of where the redacted text goes, and an ADR
- [x] (M8 Step 1 and ADR 0017: citation-only, ids renamed by migration 0010) Todo before any commercial release: review of framework and pattern names (Kantor "Four-Player Model", "Structural Dynamics" and the pattern names; "SYMLOG"). Decide between citation-only headings and keeping the names. Renaming `kantor` then needs an alias or a migration, since its id is stored in `lens_run`
- [ ] Todo (from Step 3, C1): store detected patterns and add group trends ("untested agreement in the last 3 meetings"). Earlier sessions can be recomputed from stored findings; a withdrawal leaves gaps. Needs a group-trend design (consent scope, wording, place in the report)
- [ ] Possible later (from Step 3, A2+): covert opposition as "possible", described by order only (a follow, then an oppose of the same move by the same person), once a live fixture shows it; the name implies hidden intent (rule 4)
- [ ] Possible later (from Step 4b, C1c): pool a person's interaction-field acts across sessions in trends, so a quiet person gets a position (needs role_profile consent)
- [ ] Possible later (from Step 4b, A1c): code intensity (mild or strong) per pole, if coaches find positions too flat; lens version 2, a fixture with gold intensities and a paid re-recording
- [ ] Possible later (from M3): exclusion as "[non-participant]"; NER spike; consent re-confirmation on a new template; `people delete`; coach flags on findings; interruption quotes in the report; session head count for the even share (migration 0004); keep or replace `session.source`
## M5 — Playbook and suggestions loop (done, v0.5.0)
Full plan with prompts: docs/implementation-plan.md, Milestone 5.
- [x] Step 0: carry-overs from the M4 close: an ADR for M4's lens-contract changes (you run `/adr`); cleanups (third copy of manifest parsing, `[Theory]` merges, report dictionaries); latent reply/participant assumptions; tell the summary which lenses didn't complete
- [x] Step 1: ADR for the playbook format, trigger matching in code and remedy selection (you run `/adr`; ADR 0012)
- [x] Step 2: store detected patterns per session (migration 0006 `detected_pattern`; `lens_run.patterns_complete` tells none found from not all stored and never looked); withdrawal deletes patterns naming the person, merge moves them
- [x] Step 3: `playbook/` entries as data with a schema (trigger, name and source, remedies with an audience, success check); two or three to start (courteous compliance, serial ignoring, low speaking share; `PlaybookLoader`, not yet called from the CLI: Step 4 loads it before matching and adds the CLI copy and CI check)
  - [ ] Possible later (from Step 3, D1): OR-triggers, group-level metrics (e.g. talk-share spread) and two-subject triggers (one person's code share plus everyone else's); each is a schema and matcher change
- [x] Step 4: trigger matching in code over stored trends and patterns (`PlaybookMatcher` in Core, `TrendStore.GroupHistoryAsync`; analyze prints matches to stderr until Step 7's section; the current session must be in the matched streak; a person entry needs `suggestions_about_me` and `role_profile`, a group entry counts only patterns whose people all grant `group`; ADR 0012 amended; nothing stored)
- [x] Step 5: remedy selection: one bounded, schema-checked call per match; remedy and evidence ids checked in code; ids stored, never the explanation
  - [x] Step 5a: `playbook/selection/` call (`SelectionLoader`, `SelectionRunner`, `RemedySelection` in Core) behind `analyze --suggest`; first two matches; bounded redacted lines of this meeting; remedy, evidence and pseudonym checks in code; printed to stderr, nothing stored; ADR 0012 amended
  - [x] Step 5b: migration 0007 (you run `/new-migration`): `suggestion` and `suggestion_participant`; skip a match with an open suggestion for the same entry and subject; withdrawal deletes, merge moves (`SuggestionStore`; a re-run replaces only with a kept answer; ADR 0012 amended)
- [x] Step 6: next-session checks: improved, unchanged or worse (`SuggestionCheck` in Core, `CheckStep` before matching on every analyze, free; the first like-for-like later session; worse is strictly past the suggestion's own session; closed when the entry version or the lens changes; evaluated again on every run, only changes stored; printed to stderr until Step 7; no migration; ADR 0012 amended)
- [x] Step 7: coach-only "Suggestions" report section above the consent footer (new suggestions with remedies, explanation, timestamps and check; last time's checks; matches not suggested and why); the playbook steps run before the report is written; matches, suggestions and checks leave stderr; a person's check only with the matcher's consent, otherwise counted; ADR 0012 amended
- [x] Step 8: eval for remedy selection (`evals/Huddlefield.Evals`, 24 hand-written cases with gold, code graders plus an Opus judge calibrated on `evals/selection/judge/checks.json`; baseline 24×3 on Sonnet in `evals/selection/baseline.json`: fit 50 % ± 20, supported 71 % ± 15, behaviour only 99 %, kept/grounded/numbers 100 %; $1.24)
  - [ ] Possible later (from Step 8, `/claude-api hillclimb`): the first pick never goes to the team remedy `rotate-the-observer` (0/9 where it is gold) and leans to facilitator remedies; most unsupported answers claim a line they didn't cite once the 5-id evidence cap is full (cap or prompt); answers are identical across reps, so 1 rep may do for screening
- [x] Step 9: close M5 (review, learning log, plan markers, `v0.5.0`, M6 step plan); `/code-review xhigh` over `v0.4.0..main` (10 findings), architecture-reviewer (2 should-fixes, 3 notes), `/security-review` (none); fixed in the close PR except the head count (M6 Step 0); ADR 0012 amended

## M6 — MCP server; Python assistant (Agent SDK) (done, v0.6.0)
Full plan with prompts: docs/implementation-plan.md, Milestone 6.
- [x] Step 0: carry-overs from the M5 close: `session.people` head count (migration 0008; earlier sessions backfilled with their stored count at the upgrade) for `speaking_share_vs_even` and the even share in trends, so a withdrawal can't shift past shares or flip a stored check; a transcript with no speakers stores NULL; an older meeting analysed late no longer matches when a later stored meeting would check its suggestion, even one the trigger skips (the matcher asks `SuggestionCheck`), so the "already checked" guard stays a free backstop; the matcher records the lens it counted each pattern condition from (`PlaybookMatch.PatternLenses`) and the selection cites only that lens; ADR 0012 amended. Open, latent while only kantor has detectors: the look-back still tries a group suggestion's lenses in id order, because the counted lens isn't stored with the suggestion (needs a migration)
- [x] Step 1: ADR 0013 for the MCP server (you run `/adr`): `huddlefield mcp --team` bound to one workspace, read-only store, stdio only; four free read-only tools (no `run_lens`, no writes); pseudonyms only out and in (a name argument is `invalid_input`, not echoed); never the file name, hash, names, aliases, org position, consent source, text or map; consent read per call: a session's metrics only when everyone counted still grants `group` (else the session is withheld: no share by subtraction), a finding only when all its participants grant the lens scope, patterns `group` from all, a person filter or `compare_sessions` also `role_profile`; anything left out is counted; an unknown and a non-consenting pseudonym look the same; errors `{category, retryable, message}` never echo input; the assistant's `PreToolUse` hook allows only these tools; architecture.md updated
  - [ ] Possible later (from Step 1): `run_lens` over MCP (paid; transcript path and identity/consent flow from a client); a text opt-in once `transcript_retention` storage exists; a pair-trend tool (after the `pairs` consent decision, M4 5b); Streamable HTTP with auth. Each needs an ADR 0013 amendment or a new ADR first
- [x] Step 2: `Huddlefield.Mcp` skeleton on `ModelContextProtocol.Core` 2.4.0: `huddlefield mcp --team` over stdio (store opened read-only per call, never migrated), `list_sessions` (newest first, at most 100, completed lens ids only, `total`/`not_shown`), structured errors with fixed messages; CI smoke test (initialize, list tools, call, no names or file name in the output, unknown team exits 1)
- [x] Step 3: read tools: `get_session_metrics`, `get_findings`, `compare_sessions`; consent in code per call; structured errors; "when not to use" in each description
  - [x] 3a: `get_session_metrics` and `compare_sessions` (one person, one metric; at most 100 points; withheld sessions counted; pseudonyms only for people who grant `role_profile`); rule 2 narrowed for MCP tool results
  - [x] 3b: `get_findings` with patterns; lens scopes read from the bundled `lenses/*/lens.json` at startup, failing closed; participants without `role_profile` get per-result labels, as in `get_session_metrics` (per meeting, by first appearance); a pattern needs `group` and the lens scope; at most 300 items; ADR 0013 amended
    - [x] Open (from 3b review, done in M7 Step 0b): store the consent scope per `lens_run` (migration) before any lens's `consent_scope` changes; until then `get_findings` checks today's `lens.json` scope
- [x] Step 4: resources (`lens://<id>`, playbook entries) and a debrief prompt: `lens://<id>` serves lens.json metadata and prompt.md's codes section (first heading after `# Role`; never the instructions); `playbook://<id>` as a reference catalogue only (suggestions stay with `analyze`); `debrief(session_id)` is a fixed template walking the tools, no store read; unknown URI, prompt or bad argument get fixed protocol errors; the CLI loads lenses and playbook through Llm and passes them in; ADR 0013 amended
- [x] Step 5: `.mcp.json` (built CLI, defaults to the synthetic `tryout` store; `HUDDLEFIELD_TEAM`/`HUDDLEFIELD_DB` switch it) and `docs/mcp-clients.md` (Claude Code user scope, Claude Desktop config and folder rule, residual shell route); `.claude/settings.json` denies `~/.huddlefield` and `./.huddlefield` to file tools and `sqlite3`, checked in CI; `scripts/new-tryout-store.ps1` with two longer synthetic samples covering an anon label, a withheld meeting and a too-short meeting; headless `claude -p` try-out (8 questions, 2 paid kantor calls for the seed): no names or text leaked, names refused; tuned: server `instructions` (the user is the coach, pseudonyms via `huddlefield people list`), `get_findings` leads with its required arguments, `list_sessions` says what an empty lens list means and that it doesn't show whether numbers can be shown
- [x] Step 6: `assistant/` (Python 3.12, `claude-agent-sdk` 0.2.182, pinned): only the four Huddlefield tools; `PreToolUse` hook denies every other tool (nothing that could return transcript text; no text opt-in, ADR 0013); `tools=[]`, `strict_mcp_config`, `setting_sources=[]`, `dontAsk`; startup check lists the server's tools and refuses to start on any extra or missing one (free); model by name from `lenses/models.json`; key from `HUDDLEFIELD_ANTHROPIC_API_KEY` (other logins, endpoints and providers cleared for the run); 20 turns and $1.00 per question; MCP resources not allowed yet; pytest with a stub stdio server, no model call; CI job (ubuntu + windows: ruff, pytest, pip-audit)
- [x] Step 7: researcher and writer subagents (SDK `agents`, `tools=["Agent"]`, both on the coach's `--model`); the hook decides per calling agent (coordinator: only `Agent` for `researcher`/`writer`; researcher: only the four tools; writer: nothing; other agent types denied); Claude Code auto memory and `CLAUDE.md` switched off for the run (the live init showed auto memory on despite `setting_sources=[]`); `recording.py` + `scripts/record_run.py` (paid, try-out store only, system messages dropped, model ids replaced, refuses try-out names); one live try-out ($0.14, 3 coordinator turns): researcher made 15 tool calls (one `consent` error for the withheld meeting, reported as withheld), writer none, no denials, no names; replay tests on the recording; ADR 0013 amended
- [x] Todo before the MCP server is used on real people (from Step 3, rule 2 narrowed in ADR 0013; done in M7 Step 0): consent template
  v2 saying that stored numbers and codes (pseudonymized) reach the coach's Claude app, and that a withdrawal can't
  recall what that app already received; v1 stays as is (templates are never edited once used). Blocks real-data
  use only: the Step 5 try-out runs on synthetic sessions
- [x] Step 8: close M6 (learning log, plan markers, `v0.6.0`, M7 step plan); `/code-review xhigh` over `v0.5.0..main` (14 findings), architecture-reviewer (2 should-fixes), `/security-review` (none; 2 notes); fixed in the close PR: anonymous-label ties ordered by a per-meeting hash, the API key kept from the MCP server, JSON null as an absent argument, same-day `list_sessions` order, `PlaybookMatch` checked when made, single quotes in `--huddlefield`, test teardown, a reference test for `Huddlefield.Mcp`, one date filter and one pseudonym writer; ADR 0013 amended. Carried to M7 Step 0: the rest below
  - [x] Carried (C4/C12, done in M7 Step 0): a speaker withdrawn before migration 0008 with zero words: the backfilled head count and the MCP-only workaround for it should live in one place (Store) or be dropped with a note
  - [x] Carried (C11, open since M6 Step 0; done in M7 Step 0b): store the counted lens with a group suggestion (migration), so the look-back doesn't try lenses in id order
  - [ ] Possible later (C10): `FindingCatalog` reads each table twice for a person filter; one query each when stores grow

## M7 — Claude Code in CI (review workflow), eval gate (done, v0.7.0)
- [x] Step 0: carry-overs from the M6 close (consent template v2, C4/C12, C11, `lens_run` stores its consent scope)
  - [x] 0a: template v2 (Claude app, withdrawal limit; v1 pinned); the MCP server grants nothing before v2;
    `consent verbal`/`attest --template`; completeness moved to `SessionMetrics.Complete` (C4/C12); ADR 0013 amended
  - [x] 0b: migration 0009: the counted lens stored with a group suggestion (C11; the look-back checks only it, NULL
    before 0009 keeps id order); `lens_run.consent_scope`, `get_findings` needs both the stored and today's scope
    (NULL: today's only); ADRs 0012 and 0013 amended
- [x] Step 1: ADR 0014 for Claude in CI (headless read-only review, split key/write-token jobs, CI keys in a capped
  Console workspace, weekly eval gate that blocks release tags, not merges)
- [x] Step 2: `claude-review.yml`: headless read-only review of a PR (`--restricted`, Read/Grep/Glob, base-commit
  instructions, keyless `post` job, $1.00 cap; `scripts/check-claude-review.ps1` in CI keeps the limits). Dormant: no
  key set (decided 2026-11-17), so it skips with a notice; reviews stay local (architecture-reviewer, `/code-review`,
  `/security-review` before each PR)
  - [ ] Todo, possible later (after the repo goes public, if outside PRs arrive): enable the CI review. Create the
    `huddlefield-ci` Console workspace ($40/month) and the federation rule (`docs/ci-secrets.md`; no key since Step 5),
    set `ANTHROPIC_FEDERATION_RULE_ID` and `ANTHROPIC_ORGANIZATION_ID` in environment `claude-review`, then a first
    labelled run (paid, ask first) to confirm OIDC under `--restricted`, the comment, the cost and `--max-turns`.
    First settle the environment rule (M7 close review): `claude-review` has no branch or reviewer rule, so a
    same-repo PR can edit the workflow and its check scripts together; a required reviewer closes it (ADR 0014)
- [x] Step 3: eval gate, local (decided 2026-11-17): `scripts/eval-gate.ps1` (paid) runs the live lens tests, then
  `evals -- gate` compares the selection eval with the baseline (drop below mean − max(ci95, 0.02) fails; a changed
  model, version or case count needs a new baseline) and writes the committed `evals/gate/last.json` with a hash of the
  prompt files; `.githooks/pre-push` refuses a `v*` tag unless the free `gate-check` passes; ADR 0014 amended
  - [ ] Todo, possible later (after the repo goes public, or when wanted): run the gate in CI. An `evals.yml`
    (`workflow_dispatch` first, then weekly and on pushes to `main` touching the prompt files) with the key in
    environment `evals` in the capped `huddlefield-ci` workspace; estimate the monthly cost and ask before the schedule
  - [x] Before tagging `v0.7.0` (Step 6): one paid gate run to write the first record (2026-11-19 UTC, the evening of 2026-11-18 local; $1.33: passed, no
    metric dropped; lens tests 4/4)
- [x] Step 4: `release.yml` on a `v*` tag: a read-only `build` job refuses a tag that isn't `vX.Y.Z` on `main`, runs the
  free `gate-check`, builds, tests, packs the tool with the tag's version (csproj `0.0.0-dev`) and checks the installed
  package (`scripts/test-tool-package.ps1`, also in `ci.yml`), and takes the notes from the milestone's
  `(done, vX.Y.Z)` plan section and learning-log entry (`scripts/release-notes.ps1`, tested in `ci.yml`); a `release`
  job (`contents: write`, no checkout) creates the GitHub release with the `.nupkg`; `workflow_dispatch` is a dry run;
  no registry publish; ADR 0014 amended
  - [ ] Todo, possible later (after the repo goes public): publish to nuget.org (trusted publishing over OIDC, Step 5's
    pattern); Claude-drafted release notes (needs an app key in CI). Release notes copy the plan section and the
    learning-log entry verbatim, so read both as public text before the first public release
- [x] Step 5: least privilege in every workflow: `permissions: {}` at the top and a scope list per job, write only for
  the review's `id-token`, `post`'s `pull-requests` and `release`'s `contents`; actions pinned by full SHA with a version
  comment (Dependabot, monthly, grouped); `persist-credentials: false` on every checkout; the review authenticates by
  Claude API workload identity federation (GitHub OIDC, rule on environment `claude-review`), so CI holds no stored
  secret (`CLAUDE_CI_API_KEY` retired unset); `scripts/check-workflows.ps1` + tests in CI; `docs/ci-secrets.md` audit
  table and a history scan (nothing key-shaped); ADR 0014 amended
  - [x] After merge (approved 2026-11-18): repository settings `sha_pinning_required` and GitHub-owned actions only,
    set 2026-11-18 after the M7 close merged (`docs/ci-secrets.md`)
- [x] Step 6: close M7 (learning log, plan markers, `v0.7.0`); `/code-review xhigh` over `v0.6.0..main` (12 findings),
  architecture-reviewer (1 must-fix: no gate record; 3 should-fixes), `/security-review` (none); fixed in the close PR:
  five ways past `scripts/check-workflows.ps1` (trigger in `on: x` / `on: [x]` form, `#` lines inside `run: |` dropped,
  job keys and permission lines with comments skipped, `actions/github-script` unscanned), `pre-push` one `v*` tag per
  push, release-notes headings in code fences (nested fences too), `gate-check` warns when the Llm, Core or Privacy
  code changed since the gate's commit, quoted keys, flow mappings and `key :` fail the workflow check, `eval-gate.ps1` free `gate --preflight` before the paid lens tests, `--template`
  comments; the first gate run; ADR 0014 amended. Answered: the comment's byte cut (gh replaces a split character
  with U+FFFD; the `post` job may not run an interpreter), the environment rule (todo under Step 2)

## M8 — Public release (current)
Coaches and developers on Windows, macOS and Linux; a new org repo starting from one clean commit; Apache-2.0 with a
DCO (legal review, Step 1). Open todos above (CI review, CI gate, nuget.org) land in Step 6.
- [x] Step 0: rename ConvoLens to Huddlefield (ADR 0015): paths, namespaces, tool command, MCP server name, env vars,
  store folders, consent templates v1/v2 (one-time exception), history docs. Todo: one paid gate run before the next tag
- [x] Step 1: legal review (2026-11-27; not legal advice, kept private). Public outcomes: a narrow intended purpose
  (`MarkdownReport.IntendedUse`), framework names only in citations (ADR 0017), Apache-2.0 with a DCO (ADR 0018), a
  license allowlist and notices for dependencies (ADR 0016), consent templates labelled as samples
  - [x] Todo (before Step 6): framework names citation-only (ADR 0017): lens `action-modes` v3, neutral pattern and
    playbook names, Kantor only in the framework and citation fields with a non-affiliation note; closes the M4 todo.
    Migration 0010 renames the ids in stored results
    - [ ] One paid gate run before the next tag (ask first)
  - [ ] Todo, waiting: a further legal check before a hosted or paid tier, or real employee data at scale
  - [ ] Possible later: `people export` (everything stored about one person, GDPR access and portability), with
    `people delete`; a default retention period
- [x] Step 2: file-by-file audit of what goes public (its checklist was finished and removed in Step 6c). No secrets, emails, local paths or real transcripts; the legal review stays out of the public repo
  (its outcomes go into Step 4 docs); process files go public once the "private repo" wording is fixed
  - [x] Todo (Step 6): the changes in the audit's table; a new ADR or amendment for ADR 0014's private-repo
    assumptions; a `main` ruleset; approval for first-time contributors' workflow runs; an `AUTHORS` file
    for "The Huddlefield Authors" (`<Authors>` and the copyright line in `NOTICE`)
- [x] Step 3: distribution (ADR 0016): `release.yml` adds six self-contained single-file downloads (win, linux,
  osx; x64 and arm64; each built on its own OS, the host one run), with `SHA256SUMS`; CI checks the
  host download on every PR. The Python assistant's package was dropped from releases later (ADR 0019). Unsigned apart from macOS ad hoc
  - [x] From Step 1: `THIRD-PARTY-NOTICES.md` and `third-party/` in the tool and every download, generated from the
    package metadata (`scripts/third-party-notices.ps1 -Check` in CI; MIT/Apache-2.0/BSD allowlist); no Claude Code binary in any package (checked)
  - [ ] Todo (Step 6): nuget.org with trusted publishing; build provenance attestations
  - [x] Todo (Step 4 docs): SmartScreen and macOS quarantine on first run; checking `SHA256SUMS`; code signing and
    notarization stay open (cost and a new credential)
- [x] Step 4: user and developer docs in `docs/guide/` (get-started, install, coach-guide, developer-guide), README
  rewritten. Docs site: plain Markdown now
  - [ ] Todo (Step 6): pick a site generator and deploy the guides to huddlefield.ai
  - [x] From Step 1: a narrow intended purpose (a coach's team-development work; not hiring, pay, discipline or
    performance rating) in README, coach guide, `--help` and the report footer; use the API or a commercial Claude
    plan with the MCP server; duties of the coach or organisation (lawful basis, DPIA, access requests); consent
    templates labelled as samples, and template v3 with Art. 13 placeholders; "not affiliated with Anthropic".
    Done: `MarkdownReport.IntendedUse` in the report footer, `--help` (CI smoke checks both) and `trend person`, v3 is the default
    form (v2 now hash-frozen), CI smoke and the try-out store use v3
- [x] Step 5: a long synthetic meeting, then the user's docs-first manual test (Windows and WSL; Mac skipped)
  - [x] `samples/team-planning-long.vtt`: the demo team (Dana, Sam, Kai, Priya), 25 minutes, 323 cues, 4
    interruptions, with the four Kantor patterns written in; three chunks per lens (150, 156 and 29 utterances with
    the 6 context lines), checked free in `LongSampleTests`. Not in the try-out store (the assistant's recording
    stays valid). Get-started and the coach guide mention it and chunking's cost
  - [x] The manual test: `docs/manual-test.md` (archives from a `release.yml` dry run; Windows, Mac, WSL Ubuntu);
    findings in its table, blockers fixed before Step 6. Windows done 2026-11-30, WSL 2026-12-23, Mac skipped
    (no Mac available; Gatekeeper and the `xattr` step untested by hand)
  - [x] From the WSL run: the assistant allows Python 3.12 or later (`requires-python = ">=3.12"`; Ubuntu 26.04 ships
    3.14 only); CI runs it on Windows with 3.12 and Ubuntu with 3.14; install drops `pipx install --python 3.12`
  - [x] From the WSL run (blocker): the Linux downloads need libicu, missing on a fresh Ubuntu. The install guide
    names the package; building without ICU was dropped, because accent folding then fails and "Jose" stayed in
    the text for José (rule 2). `AccentFolding` (Core) replaces the two copies in `IdentityResolver` and `Redactor`
    and refuses without ICU; `analyze` stops first with the fix. CI runs those tests and the smoke test without ICU
  - [x] From CI on PR #85: the runner's new SDK 10.0.405 bundles runtime 10.0.16, whose notices (now with ICU's)
    matched no `third-party/` file. `global.json` pins SDK 10.0.405 exactly (`rollForward: disable`), the DI
    package follows its runtime (10.0.16, transitive pinning), and `setup-dev.ps1` installs the pinned SDK. A .NET
    update is now a reviewed PR (developer guide)
  - [x] Paid, run 2026-11-27 (about $0.66): the three lenses live on the long meeting. All completed, none
    inconclusive; findings spread evenly over all 25 minutes (no part thinner than another); 1 reply-relations
    finding dropped for bad evidence. 150 holds: no change. Output, not input, is most of the cost (49k output vs 85k
    input tokens; the summary call alone reads 34k). Found: the summary input passes `SpeakingShare` unrounded
    (`Synthesis.cs`), so the model quoted "0.37723993483825935". Fixed: rounded to 3 decimals, the report's 37.7 %
- [ ] Step 6: the `huddlefield` org repo, nuget.org trusted publishing, huddlefield.ai, the first public tag
  (one session and PR per part)
  - [x] 6a: framework names citation-only (ADR 0017, the Step 1 todo)
  - [x] 6b: the audit's file changes: `LICENSE`, `NOTICE` (in every package too), `AUTHORS`, `CONTRIBUTING.md` with the
    DCO (ADR 0018), ADR 0014 amended for a public repo; the legal review removed from the tree
  - [x] 6c (public since 2026-12-30): the org repo from one clean commit, a `main` ruleset, approval for first-time contributors' runs
    - [x] A CI check that each PR commit is signed off (DCO): the `dco` job, `scripts/check-dco.ps1`; it covers the
      maintainer's and Dependabot's commits too
    - [x] `SECURITY.md`; the audit file removed; ADR 0015 and 0017 reworded; write tokens for fork PRs need no
      setting (GitHub offers it to private repos only)
    - [x] The clean commit, signed off, with a GitHub noreply address; then the settings in `docs/ci-secrets.md`:
      Actions, the `main` ruleset, fork-run approval, secret scanning with push protection, private vulnerability
      reporting
    - [x] From the manual run before going public: the assistant prints names (`--codes` keeps P1; ADR 0013 amended), says
      when the API key is rejected, and no longer shows the claude.ai connectors notice
    - [x] Assistant follow-up questions, with typed names turned into codes before anything is sent
    - [x] The assistant in .NET, `huddlefield ask` (ADR 0019; the Python one stays in the repo, fixes only)
      - [x] The decision and the name rules (`QuestionNames` in Privacy; same cases as `names.py`)
      - [x] The command: tool loop in Llm, $1.00 cap in code, confirmation and follow-ups, a free `--check-only` in CI
      - [x] Compared on three practice questions (same findings, a third of the cost): releases ship only `ask`; guides updated
    - [x] A totals-only report to share with management, and consent wording on who sees results (ADR 0020)
      - [x] Form v4: who sees results, `huddlefield ask`, and the `share_totals` scope (migration 0011); `ask` needs v4
      - [x] The report: `huddlefield totals`, averages over 3 or more meetings of 5 or more people; rates per 10 minutes of
        real meeting length (migration 0012: meetings stored before it need `analyze` again)
  - [ ] 6d: nuget.org trusted publishing, build provenance attestations
  - [ ] 6e: huddlefield.ai: a site generator and the guides
  - [ ] 6f: close M8 and push the first public tag. The org repo has no `v0.7.0` tag, so review `v0.7.0..main` against
    the private repo's tag; drop the "no public release yet" notes (README, install, get started)
  - [x] From Step 1: `LICENSE` (Apache-2.0) and `NOTICE`; DCO in `CONTRIBUTING.md` before the first outside PR

## M9 — Personality-type lenses, research first (proposed; after the totals report, Step 6c, and M8)
Goal: find out whether types can be read from meetings (Myers-Briggs first, Socionics later) before building it into the
product. Nothing here is decided until its ADR; until then rule 4 (no personality types) holds everywhere.
- [ ] Step 1: a behaviour lens for what these models talk about (e.g. asks for facts, explores possibilities). Codes describe
  acts, never a type, so rule 4 and today's findings format stay. Check which consent scope and form cover it
- [ ] Step 2: invented samples, written without the API: 6 people across 4 meetings, with who is which type in a separate
  answer key that never enters a transcript or a model call
  - The same person in different roles; quiet people who aren't introverts and talkative people who are; people with no
    clear type (right answer: "not enough evidence"); strong and subtle versions
  - They test the mechanics (evidence, combining meetings, "not enough evidence", consistency), not whether types can be
    read from real people: the writer and the model share the same textbook picture
  - Runs on them are paid: ask before each one
- [ ] Step 3: a test outside the product with volunteers who know their type and agreed in writing to this test. Compare blind
  guesses with their types, with always guessing the most common type, and across meetings of the same person. Set the
  pass mark before the first run. If it isn't clearly beaten, stop here and keep only the behaviour lens
- [ ] Step 4, only if Step 3 passes: an ADR replacing rule 4 for this feature only; a second stage that combines a person's
  meetings into a leaning per scale with a confidence, or "not enough evidence", never a bare type; storage deleted on
  withdrawal; an accuracy check in the eval gate
- [ ] Step 5, only if Step 3 passes: consent form v5 (v1 to v4 promise "never labels personality") with its own tick box; the
  person sees and can correct or reject their result first; never in the management report, nor in `ask` unless v5 says so.
  Before any real team: a lawyer on profiling at work (EU AI Act, GDPR) and on the type names' trademarks
- Alternative kept open: people enter their own type from a test they took, and nothing is guessed (also needs v5)
