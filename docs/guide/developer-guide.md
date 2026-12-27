# Developer guide

Huddlefield is a .NET 10 CLI. The older Python assistant stays in the repo but isn't released (ADR 0019). The rules every change follows live in
[`CLAUDE.md`](../../CLAUDE.md) (read by people and by Claude Code alike). This guide covers getting set up and finding
your way around.

## Set up

You need Git, the .NET SDK version pinned in `global.json` (exactly that one) and PowerShell 7. Python 3.12, the
oldest version the assistant supports, is needed only for `assistant/`. On Windows, `scripts/setup-dev.ps1` installs
them, plus gh, VS Code and Claude Code:

```powershell
pwsh -NoProfile -File scripts/setup-dev.ps1
git config core.hooksPath .githooks   # the pre-push hook: no direct pushes to main, gate check on v* tags
```

On macOS and Linux, install the same tools with your package manager. Every script runs in `pwsh`.

## Build, test, format

```
dotnet build -warnaserror
dotnet test
dotnet format --verify-no-changes
```

Tests never call the live API: lens contract tests replay the `recorded.json` responses in `lenses/*/fixtures/`.
The assistant has its own: in `assistant/`, `pytest`, `ruff format --check .`, `ruff check .`, `pip-audit
--skip-editable` (setup in [`assistant/README.md`](../../assistant/README.md)).

Run the CLI from source:

```powershell
dotnet run --project src/Huddlefield.Cli -- workspace init demo --db ./scratch.db
```

`analyze` needs every speaker linked and consenting first, so follow [Get started](get-started.md) from step 4 with
`dotnet run --project src/Huddlefield.Cli --` in place of `huddlefield`.

`pwsh -NoProfile -File scripts/new-tryout-store.ps1` builds a synthetic store in `./.huddlefield/` for the MCP server
(`.mcp.json`).

## Free and paid commands

Anything that calls a model is paid and needs `HUDDLEFIELD_ANTHROPIC_API_KEY`. Ask before running:

- `analyze --lens …`, `analyze --suggest` (when something matches), `ask`, the Python assistant;
- `HUDDLEFIELD_LIVE_TESTS=1 dotnet test --filter live=true` (live lens tests; add `HUDDLEFIELD_RECORD_FIXTURES=1` to
  re-record);
- the evals in `evals/Huddlefield.Evals` and `scripts/eval-gate.ps1` (about $1.30), which a release tag needs.

Everything else (build, tests, MCP server, trends, `-- gate-check`, the packaging checks) is free.

## Where things are

| Path | What |
| --- | --- |
| `src/Huddlefield.Core` | Session model, pipeline, lens contract, validation. No I/O, no model calls |
| `src/Huddlefield.Ingest` | Transcript adapters (VTT) → normalized `Session` |
| `src/Huddlefield.Privacy` | Redaction and pseudonyms; the map never reaches a model |
| `src/Huddlefield.Store` | SQLite, plain SQL, numbered migrations: the only database I/O |
| `src/Huddlefield.Llm` | The only project that calls Claude (`IChatClient` over the `Anthropic` package) |
| `src/Huddlefield.Reports` | Markdown report rendering |
| `src/Huddlefield.Mcp` | Read-only MCP server |
| `src/Huddlefield.Cli` | The `huddlefield` command |
| `lenses/`, `synthesis/`, `playbook/` | Lenses, the summary and playbook entries, as data (JSON, prompts, schemas) |
| `consent-templates/` | Consent forms `v<n>.md`, never edited once used |
| `assistant/` | The older Python assistant (Claude Agent SDK), not released; `huddlefield ask` replaces it |
| `tests/`, `evals/` | xUnit tests; gold fixtures and the eval runner |

Deeper reading:

- [architecture](../architecture.md): pipeline, data model, consent, LLM data flow, CI/CD;
- [the ADRs](../adr/): decisions already made, and why;
- [the lens catalogue](../lenses.md);
- [the plan](../plan.md): the current milestone.

## The rules that don't bend

The seven architecture rules in `CLAUDE.md` are checked in review. In short:

- the pipeline order is fixed in code, and Claude makes only bounded, schema-checked judgments;
- only redacted, pseudonymised text reaches a model;
- every model output is validated, and findings need utterance evidence;
- roles and behaviour, never personality or diagnoses;
- consent is checked in code per person and scope;
- identity is decided by code and the coach;
- text only.

## Common changes

- **A new lens** is data, not code: use the `new-lens` skill (`.claude/skills/new-lens`), which creates
  `lenses/<id>/` with `lens.json`, `prompt.md`, `schema.json` and fixtures.
- **A store change** is a new numbered migration (`new-migration` skill).
- **A decision** gets an ADR (`adr` skill). Don't reverse an accepted one without a new ADR.
- **A dependency** must be checked for deprecation and vulnerabilities (`dotnet list package --deprecated` and
  `--vulnerable`, each with `--include-transitive`). Then regenerate the notices:
  `pwsh -NoProfile -File scripts/third-party-notices.ps1` (CI fails on drift, or on a license off the
  MIT/Apache-2.0/BSD allowlist).
- **A .NET update** sets the new SDK in `global.json` and, in `Directory.Packages.props`, the version of
  `Microsoft.Extensions.DependencyInjection.Abstractions` to that SDK's runtime version
  (https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json). Then regenerate the notices: the
  downloads bundle that runtime, and its notices must be in `third-party/` (`scripts/test-download.ps1` checks).
- **CLI behaviour** changes update the smoke test in `.github/workflows/ci.yml` in the same PR.

## Pull requests

[`CONTRIBUTING.md`](../../CONTRIBUTING.md) covers the sign-off (DCO) and what never to post. Work on a branch. Changes reach `main` only through a PR with green CI. Commit subjects are imperative, 72
characters at most, and name the milestone ("M8: …"). CI builds and tests on Windows and Linux (macOS is built and run only in the release workflow). It checks
formatting, the sign-offs, the third-party notices, the workflow limits, the tool package, the host download and the Python
assistant. Releases are tags on `main` (see `CLAUDE.md`, "Release").
