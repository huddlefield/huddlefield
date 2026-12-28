# Huddlefield

Open-core tool that analyzes conversation transcripts through psychology/sociology "lenses"
(action modes after Kantor, an interaction field after Bales & Cohen's three dimensions, Bales IPA,
turn-taking) and produces reports with trends and suggestions for coaches.

## Docs (read on demand, not every session)
- `docs/architecture.md` – full architecture: pipeline, lenses, data model, consent, LLM data flow, CI/CD.
- `docs/implementation-plan.md` – milestones with step-by-step prompts.
- `docs/plan.md` – short checklist; the current milestone is the one marked `(current)`.
- `docs/guide/` – user and developer docs (get-started, install, coach-guide, developer-guide). The intended-use
  sentence is `MarkdownReport.IntendedUse` (report footer, `--help`, `trend person`), repeated in README, coach guide
  and consent v4: change them together.
- `docs/adr/` – decisions already made; don't relitigate them without a new ADR. ADR 0015: formerly ConvoLens.

## Stack
- .NET 10 (LTS), C# latest, nullable enabled, warnings as errors.
- Claude via the official `Anthropic` NuGet package, always behind `Microsoft.Extensions.AI.IChatClient`.
- Python 3.12 or later, only in `assistant/` (Claude Agent SDK; develop on 3.12, CI also runs 3.14). Nothing in `src/` depends on Python.
- Dev OS: Windows 10/11, PowerShell 7. Scripts must run in `pwsh`.

## Layout
- `src/Huddlefield.Core` – Session model, pipeline orchestrator, lens contract (`LensDefinition`, `ILensRunner`; ADR 0005), validation. No I/O, no LLM calls.
- `src/Huddlefield.Ingest` – transcript adapters (VTT first). Output is always a normalized `Session`.
- `src/Huddlefield.Privacy` – redaction and pseudonym map. The map never leaves the coach's machine and never reaches a model
  (it is persisted only in the local store, ADR 0007).
- `src/Huddlefield.Store` – the only project that does database I/O (SQLite, plain SQL, numbered migrations; ADR 0006).
- `src/Huddlefield.Llm` – the ONLY project allowed to reference `Anthropic` or call a model.
- `src/Huddlefield.Reports` – Markdown report rendering (turn-taking, lens sections, trends, consent footer). No I/O.
- `src/Huddlefield.Mcp` – MCP server for Claude apps (ADR 0013): references Core and Store only, never Llm; read-only.
- `src/Huddlefield.Cli` – `huddlefield` dotnet tool.
- `lenses/<id>/` – lens.json, prompt.md, schema.json, fixtures/. Lenses are data, not code changes.
- `synthesis/` – synthesis.json, prompt.md, schema.json for the cited summary over two or more lenses (ADR 0010).
- `tests/` – xUnit. `evals/` – gold fixtures and eval runner. `docs/adr/` – decisions.

## Commands
- Build: `dotnet build -warnaserror`
- Test: `dotnet test`
- Format check: `dotnet format --verify-no-changes`
- Run CLI locally: `dotnet run --project src/Huddlefield.Cli -- analyze <file.vtt> --team <name> [--date <yyyy-mm-dd>]`
  (needs the team's workspace with every speaker linked and consenting; stores the session's numbers and lens results,
  and a re-run of the same file replaces them; add `--lens action-modes` for a lens: paid, so ask the user first;
  `--model <name>` runs the lenses on another model from `lenses/models.json`, the only place model ids live)
- Create a workspace: `dotnet run --project src/Huddlefield.Cli -- workspace init <team> [--db <path>]`
  (default store `~/.huddlefield/huddlefield.db`; pass `--db` with a scratch path when trying things out)
- People in a workspace: `... -- people list|new|link|merge --team <team>`. With a workspace, `analyze --team`
  links speakers to its people first and stops, listing the commands to run, if a label is not linked (ADR 0007).
- Consent records: `... -- consent new|record|verbal|withdraw|list --person <P3|name> --team <team>`
  (append-only, newest record counts; forms come from `consent-templates/v<n>.md`, never edited once used (one exception before any signer: the rename, ADR 0015);
  `record`, `verbal` and `attest` need `--template v<n>`, the wording signed or used, with no default. The MCP server shows only
  people whose newest record is on v2 or later, and `ask` only on v4 or later (`ConsentFormVersion`, ADR 0020); v4, the current form,
  is a sample with Art. 13 blanks. `share_totals` is accepted only on v4 or later, never by `attest`).
  `consent attest --team <team> --scopes … --source "…" --person <p>… --members-informed` records consent given
  outside Huddlefield for named people only; a person's own choice always wins (ADR 0008).
- Team averages to share: `... -- totals --team <team> --from <yyyy-mm-dd> --to <yyyy-mm-dd>` (free; ADR 0020; `TeamTotals` in
  Core holds the rules). Stdout is only the shareable report; notes for the coach go to stderr. Never move them to stdout.
- MCP server: `... -- mcp --team <team> [--db <path>]` serves the workspace over stdio until stdin closes (read-only,
  pseudonyms only, free; stdout is the protocol, problems go to stderr). Tools: `list_sessions`,
  `get_session_metrics`, `get_findings`, `compare_sessions`. Resources `lens://<id>` (what a lens's codes mean) and
  `playbook://<id>` (reference only), and a `debrief` prompt; all static, no store read.
  `.mcp.json` runs it (built CLI, `--no-build`) on the synthetic try-out store from
  `pwsh -NoProfile -File scripts/new-tryout-store.ps1 [-Force] [-Lens action-modes]` (`-Lens` is paid: ask first).
  Client setup and the store-folder deny rules: `docs/mcp-clients.md`. Never read `.huddlefield/` or `~/.huddlefield/`.
- Ask: `... -- ask "question" --team <team> [--db <path>] [--model <name>] [--codes] [--yes]` (paid, up to about $1.00 a
  question: ask the user first; `--check-only` is free).
- Trends: `... -- trend person <P3|name> --team <team>` (stored sessions and patterns; needs role_profile consent).
  `analyze` adds an "Across sessions" section once someone has two or more stored sessions, and a coach-only
  "Suggestions" section listing the `playbook/` entries whose triggers match (code only, no model; ADR 0012). Add `--suggest` to have
  Claude pick remedies for the first two matches (paid when something matches, so ask the user first); kept answers
  are stored as ids only, and a match with an open suggestion from another meeting is not suggested again. Every
  `analyze` first checks stored suggestions against later sessions (improved, unchanged or worse; free, no model) and
  shows the checks in that section.
- Lens contract tests use recorded responses; never hit the live API in `dotnet test`.
- Live lens test (paid; ask the user before every run): `HUDDLEFIELD_LIVE_TESTS=1 dotnet test --filter live=true`.
  Add `HUDDLEFIELD_RECORD_FIXTURES=1` to overwrite each fixture's recorded.json with the live answer.
  Prompt-cache check only (two calls): add `--filter "live=true&FullyQualifiedName~PromptCache"` instead.
- PR review in CI (`.github/workflows/claude-review.yml`, ADR 0014; paid, at most $1.00 a run): dormant, no federation
  rule set, so it skips with a notice; reviews stay local. It authenticates by OIDC (no stored key); once the rule and
  its two ids are in the `claude-review` environment (`docs/ci-secrets.md`), it runs
  when a PR opens or becomes ready for review, and adding the label `claude-review` re-runs it (ask the user first). `pwsh -NoProfile -File scripts/check-claude-review.ps1` checks
  its limits and `scripts/check-claude-review.tests.ps1` that loosened copies fail (CI runs both); its instructions are
  `.github/claude-review/prompt.md`, read from the base commit. Its model id lives in the workflow (ADR 0014), not
  `lenses/models.json`.
- Workflow limits (ADR 0014, M7 Step 5): `pwsh -NoProfile -File scripts/check-workflows.ps1` (and `.tests.ps1`, CI runs
  both): `permissions: {}` at the top, scopes per job, SHA-pinned `actions/*` only, no secrets. A new credential or
  write scope changes `docs/ci-secrets.md`, the script and its tests together.
- Remedy-selection eval (paid; ask the user before every run): `dotnet run --project evals/Huddlefield.Evals -- selection
  [--reps 3] [--limit N | --cases id,id] [--variant baseline|vN] [--model <name>]` (Sonnet answers, Opus judge; results
  in `.claude/hillclimb/selection/<variant>/`, resumes; the committed baseline is `evals/selection/baseline.json`).
  `-- judge-check` (paid, ~$0.11) checks the judge on `evals/selection/judge/checks.json`; `-- null` is free.
- Eval gate (paid, ~$1.30; ask the user before every run): `pwsh -NoProfile -File scripts/eval-gate.ps1` runs the live
  lens tests, then `-- gate` (the selection eval against the baseline, on a clean tree) and writes
  `evals/gate/last.json`; commit it. A plain `-- gate` prints the comparison without writing the record.
  `-- gate-check` (free) passes only if that record passed on today's lens, playbook, synthesis and eval files, and
  warns when `src/Huddlefield.Llm`, `.Core` or `.Privacy` changed since the gate's commit; `.githooks/pre-push` runs it for every `v*` tag, one
  tag per push (ADR 0014). The script runs the free `-- gate --preflight` before anything paid. Running the gate in CI is a todo.
- Release (`.github/workflows/release.yml`, ADR 0014): pushing a `vX.Y.Z` tag on `main` after the close PR runs
  `gate-check` again (so `--no-verify` doesn't skip it), builds, tests and packs the tool with the tag's version, and
  creates a GitHub release with the `.nupkg`, six self-contained downloads (no Python assistant, ADR 0019), `SHA256SUMS`
  and notes from `scripts/release-notes.ps1 -Tag vX.Y.Z` (the plan's
  `(done, vX.Y.Z)` section and the learning-log entry, both needed; `.githooks/pre-push` checks them too). No registry publish (ADR 0016). Check locally (free):
  `pwsh -NoProfile -File scripts/test-tool-package.ps1 -Version 0.0.0-local`, `scripts/test-download.ps1 -Version 0.0.0-local -Smoke`
  (host RID; `-Rid <rid> -Out <dir>` builds another), `assistant/.venv/Scripts/python assistant/scripts/build_dist.py --out <dir> --smoke`.
- Third-party notices: `pwsh -NoProfile -File scripts/third-party-notices.ps1` regenerates `THIRD-PARTY-NOTICES.md` and
  `third-party/` after a dependency change (commit them; `-Check` fails in CI otherwise, and on a license off the
  MIT/Apache-2.0/BSD allowlist). The assistant's `assistant/THIRD-PARTY-NOTICES.md` is by hand; a test checks its pins.
- Python assistant (`assistant/`; replaced by `ask`, not released, safety and correctness fixes only (ADR 0019); venv in `assistant/.venv`, see `assistant/README.md`): from the repo root,
  `assistant/.venv/Scripts/python -m huddlefield_assistant --team <team> [--db <path>] --huddlefield "dotnet run --project
  src/Huddlefield.Cli --no-build --" "question"` (paid per question: ask first; it shows the coded question and waits for Enter, so add `--yes` without a terminal); `--check-only` only checks the server's
  tools (free). Tests in `assistant/`: `pytest`, `ruff format --check .`, `ruff check .`, `pip-audit --skip-editable`.
  A researcher subagent uses the tools and a writer subagent drafts the debrief; the replay tests use
  `assistant/tests/recordings/debrief.json`. Re-record it (paid, ask first): `assistant/.venv/Scripts/python
  assistant/scripts/record_run.py` (try-out store only).

## Architecture rules (do not break)
1. Workflow, not agent: the pipeline order is fixed in code. Claude is called only for bounded,
   schema-checked judgments (lens calls, suggestion selection).
2. Only redacted, pseudonymized text is sent to a model. Never send names, the pseudonym map,
   audio, or raw metrics history. Stored metrics never enter lens, synthesis or selection calls; they reach a
   model only as MCP tool results: pseudonyms only, consent checked per call (ADR 0013).
3. Every model output is forced through a tool/JSON schema and validated in code. Findings
   without valid utterance-ID evidence are dropped. One retry with the error, then "inconclusive".
   Exception to rules 1 and 3 (ADR 0019): `ask`. The researcher picks its own lookups and the answer is free text. What
   holds instead: only the four read-only tools, consent checked on every call, a cost limit, and nothing it writes is stored.
4. Describe roles and behaviour, never personality or diagnoses. No schema field may hold a
   personality type or diagnosis.
5. Consent is checked in code per person and per lens scope before any analysis.
6. Identity resolution (who is who) is code + coach confirmation. Never ask the model.
7. Text only. No prosody/voice/face features (EU AI Act workplace emotion-recognition ban).

## Design
- Modular: each concern lives in the project `docs/architecture.md` assigns it; references point toward Core.
- YAGNI: add a project, interface or option only when a second real consumer exists or architecture.md names it.
- KISS: prefer pure static functions and records over class hierarchies until behaviour varies.
- DRY: extract on the third copy, not the second. Same test body with different data → `[Theory]`.
- New package: before proposing it, check NuGet deprecation, known vulnerabilities and its transitive
  dependencies (`dotnet list package --deprecated`, then `--vulnerable`, each with `--include-transitive`),
  and report them.
- SOLID where it pays: one responsibility per type; I/O and model calls behind boundaries, never in Core.
- When these conflict, name the tradeoff in the plan and let the user choose.

## Conventions
- One public type per file. Records for immutable data. `async` all the way; pass `CancellationToken`.
- No secrets in code or config files. The app's API key comes from the `HUDDLEFIELD_ANTHROPIC_API_KEY`
  user env var (kept separate from `ANTHROPIC_API_KEY` so Claude Code stays on the subscription).
- New lens => use the `new-lens` skill. New decision => use the `adr` skill.
- Commit messages: imperative, <= 72 chars subject, reference the milestone (e.g. "M1: add VTT adapter").
- License: Apache-2.0 with a DCO (ADR 0018, `CONTRIBUTING.md`). A `Signed-off-by` line is a person's own statement:
  add it (`git commit -s`) only when the user asks. CI's `dco` job refuses a PR commit without one, so commit
  unsigned, then have the user run `git rebase --signoff origin/main` before the push. Check (free):
  `pwsh -NoProfile -File scripts/check-dco.ps1 -Range origin/main..HEAD`.
- Changes reach `main` only via a branch and a PR with green CI; never push to `main` directly. The public repo's
  ruleset (M8 Step 6c) enforces it, with CI jobs required by name (`docs/ci-secrets.md`: renaming one means editing the ruleset);
  `.githooks/pre-push` guards it in each clone (enable it once:
  `git config core.hooksPath .githooks`). Tags may still be pushed directly; the hook refuses a `v*` tag unless
  `gate-check` passes.

## Working style for Claude
- Plan before multi-file changes; show the plan and wait for approval.
- Write step plans in plan mode (the `opusplan` model plans on Opus and codes on Sonnet).
- One session per step: when a step's PR merges, suggest starting a new session for the next step. Context
  compacts at about 200k tokens (`.claude/settings.json`); after a compaction, re-read files before editing them.
- Each decision in a plan is a table: every option with its gain and its cost, not only the recommendation.
- A gap in architecture rules 1–7 is never "out of scope": fix it in the step or ask explicitly.
- For a rule that blocks a run, say in the plan who else it blocks.
- When CLI behaviour changes, update the CI smoke test (`.github/workflows/ci.yml`) in the same PR.
- After any change: build, test, format check. Report results; don't claim success without running them.
- Before each PR: architecture-reviewer, then `/code-review` (high) for changes in `src/`; `/security-review` too
  when Privacy, Store or the pipeline changes. Apply or answer each finding before opening the PR.
- Report CI or PR state only from a check run in the same turn (`gh pr checks`, `gh run list`), never from memory.
- At each milestone close, before the tag, in a fresh session: `/code-review xhigh` over the whole milestone
  (previous tag..main), plus `/security-review` and architecture-reviewer; fix or answer each finding in the close PR.
- Close each milestone with an entry in `docs/learning-log.md`, and in the same PR mark it
  `(done, vX.Y.Z)` in `docs/plan.md` and move `(current)` to the next milestone. No reminder needed.
- Keep changes small and focused on the current milestone (see docs/plan.md).
