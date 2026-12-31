# 0014 — Claude Code in CI: headless and read-only, split jobs, capped CI keys

**Status:** Accepted (2026-11-17). Builds on ADR 0001 (workflow, not agent) and ADR 0013 (what reaches a model).

**Context:** M7 puts paid model calls on GitHub's machines for the first time: Claude Code reviews pull requests, and
a scheduled job runs the live lens tests and the remedy-selection eval against `evals/selection/baseline.json`. A PR
diff is untrusted input to a model that would hold an API key and a repo token, so a prompt-injected run must find
neither a write tool, nor a write token, nor a shell or web tool to send data out. The repo is private with one developer, merges
about 35 PRs a month, and has no enforceable branch protection (`.githooks/pre-push` guards `main` locally). One
selection eval run costs about $1.24 (Sonnet $0.36, Opus judge $0.88); the live lens tests cost cents. CI never sees a
store or a real transcript, only fixtures and synthetic samples (rules 2 and 7).

**Decision:** `claude-review.yml` runs on `pull_request` (`opened`, `ready_for_review`, and the label `claude-review`
to re-run), skips drafts, and runs only when the head repo is this repo; `pull_request_target` is never used. Checkout uses
`persist-credentials: false`, and a step that holds no key writes the PR's diff and commit log to files. It then runs
`claude -p --restricted` from a pinned npm lockfile with JSON output, `--max-turns 20`, `--max-budget-usd 1.00`, no MCP
servers (`--strict-mcp-config` with an empty config), `--permission-mode dontAsk`, and `--tools "Read,Grep,Glob"` as
the only tools that exist (no `Bash` at all, so even `git diff --output=…` is out of reach); it never uses
`bypassPermissions`, `--allowedTools` or `--settings` (see the amendment for why). The review is split into two jobs: `review` has `contents: read` and the key and
uploads the review text as an artifact; `post` has `pull-requests: write` and no key, and posts or edits one
length-capped comment. The review is advisory, not a required check. Claude Code authenticates with its own Console
key (`CLAUDE_CI_API_KEY`, GitHub Environment `claude-review`; superseded by OIDC federation, see the Step 5 amendment); the eval job gets a second key as
`HUDDLEFIELD_ANTHROPIC_API_KEY` in Environment `evals`. Both keys live in a Console workspace `huddlefield-ci` with a
$40/month spend limit, separate from the development key. Each job has `timeout-minutes: 10` (eval: as its runtime
needs) and per-PR concurrency cancel; the review model id sits in the workflow, and a CI test checks these limits as
`ci.yml` checks `.claude/settings.json` today. The eval gate runs weekly, on `workflow_dispatch`, and on pushes to
`main` that touch `lenses/**`, `playbook/**`, `synthesis/**` or `evals/selection/**`. A failed eval opens or updates one
issue, and `release.yml` refuses a `v*` tag while that issue is open; merges are never blocked. Paid schedules are
enabled only after the user approves them, starting with manual runs.

**Alternatives considered:**
- Review on every push: about three times the runs and repeated comments for little gain.
- `pull_request_target` for fork PRs: runs untrusted code with secrets; forks aren't expected on a private repo.
- `anthropics/claude-code-action`: less YAML, but more surface and write tokens in the model's step.
- Build or test tools in the review: executes PR code next to the key; CI's own jobs already build and test.
- One job holding both the key and `pull-requests: write`: an injected run would hold both.
- Subscription token (`CLAUDE_CODE_OAUTH_TOKEN`): no extra spend, but shares the developer's limits, has no per-workflow
  cap and is tied to a personal account.
- OIDC to Bedrock, Vertex or Foundry: no long-lived secret, but a new cloud account and IAM; Step 5 revisits it.
- Read-only `Bash(git diff:*)`/`Bash(git log:*)` in the allowlist: flags such as `--output` write files; a
  precomputed diff gives the same input with no shell.
- Nightly evals: about $40/month on evals alone.
- Blocking merges on a score: not enforceable here, and model scores vary run to run.

**Consequences:** A review costs an estimated $0.30–0.80, so about $12–30 a month at ~40 runs, plus about $8 for
evals; the workspace limit is the hard cap, and Step 2's first manual runs refine the estimate (add `--max-budget-usd`
if the pinned version has it). Later pushes to a PR aren't re-reviewed unless the label is added. A regression from
code outside the watched paths can surface up to a week late, but it can't ship. Two keys to rotate, each revocable
alone. Residual risk: the runner itself has network egress and the key sits in the `review` job's environment, so a
flaw in Claude Code's tool gating could still leak it; the separate capped workspace limits the damage to that key's
budget, and it is revoked on any sign of misuse. Watch: comment length and content (the `post` job prints text only, never runs it), the workspace spend, and
that the CI limits test fails when someone loosens a flag.

**Exam link:** Claude Code configuration — headless `-p` with a scoped tool allowlist and least-privilege tokens,
because untrusted input must never meet write access and secrets in the same step.

**Amended (2026-11-17, M7 Step 2):** `--allowedTools`/`--disallowedTools` only pre-approve or block tools; they don't
stop the PR head's own `.claude/settings.json` from loading, and a hook there runs shell commands with the key in the
environment. So the review runs `claude -p --restricted` (ignores user, project and local settings files, so the head's
hooks never run; confines file tools to the working directories; refuses `bypassPermissions`), `--tools
"Read,Grep,Glob"` (the only tools that exist), `--strict-mcp-config` with an empty `--mcp-config`, `--permission-mode
dontAsk` and `--max-budget-usd 1.00` beside `--max-turns 20`. The CLI is installed from a committed lockfile
(`.github/claude-review/`, integrity hashes, `npm ci --ignore-scripts --userconfig /dev/null`, then only the CLI's own
installer, which links the pinned platform binary); the package files are taken from the base commit into a folder
outside the checkout, so a PR can't swap the binary that runs with the key. The review refuses a head tree with a
symlink (it could point the file tools at the process environment), and the comment text has key-shaped strings,
links, images and @-mentions stripped before it is posted. The review instructions (`.github/claude-review/prompt.md`), CLAUDE.md and the
architecture-reviewer checklist are read from the base commit, so a PR can't rewrite its own reviewer; only the PR that
adds `prompt.md` falls back to the head's copy and says so in the comment. Trust boundary, stated plainly: a
`pull_request` run uses the head's workflow file, so these limits stop prompt injection through PR content, not a
collaborator who edits the workflow; `scripts/check-claude-review.ps1` (run by `ci.yml`) makes such an edit fail CI
visibly. If the key is missing, the review skips with a notice and the `post` job doesn't run. If GitHub Environments
aren't available for this private repo, the key moves to a repo secret, recorded here, and the check script changes
with it. The check script strips comments and asserts on the workflow's text layout rather than a YAML parse (no YAML
parser in the toolchain); `scripts/check-claude-review.tests.ps1` loosens one limit at a time and requires each to
fail. The workflow ships dormant: no key is set (the user's choice, 2026-11-17), because with one developer the local
reviews (architecture-reviewer, `/code-review`, `/security-review`, on the subscription) already cover each PR. It is
enabled by adding the key, possibly after the repo goes public; `docs/plan.md` keeps that as a todo.

**Amended (2026-11-17, M7 Step 3):** The eval gate runs locally, like the reviews, and CI holds no eval key: the
`evals` environment and its key are deferred, and `docs/plan.md` keeps running the gate in CI as a todo.
`pwsh -NoProfile -File scripts/eval-gate.ps1` (paid, about $1.30: $1.24 for the selection eval and its judge, cents for the lens tests; ask first) runs the live lens tests and, only if they
pass, `dotnet run --project evals/Huddlefield.Evals -- gate`: the selection eval on today's files with the baseline's reps,
compared metric by metric with `evals/selection/baseline.json`. A metric drops when the run's mean falls below the
baseline mean minus the larger of the baseline's ci95 and 0.02, so a metric at 1.0 ± 0 still may not slip; a fixed
margin would raise false alarms on the noisy metrics, and a paired per-case comparison needs per-case baseline results
it doesn't have. A changed model id, selection version, judge version or case count stops the gate before any paid
call (exit 3): the baseline is re-recorded in the same PR. The outcome goes to the committed `evals/gate/last.json`
with a SHA-256 of every git-tracked file under `lenses/`, `playbook/`, `synthesis/` and `evals/selection/` (paths and contents,
CRLF read as LF). The free `gate-check` passes only when that record passed, ran with the lens tests and matches
today's hash; `.githooks/pre-push` runs it for every version tag in place of the planned open-issue check, and `release.yml`
(Step 4) will run it too. Merges are never blocked. `--no-verify` bypasses the hook, like the main guard; the lens-test
flag is trusted. Code outside the hashed paths isn't covered, as before; the gate refuses a dirty tree, so the record always describes a commit; a stopped run resumes, a finished one is moved
aside so a re-run takes a new sample, and only the script (`--lens-tests passed`) writes the record. The hook gates
`v<digit>` tags only. Exit codes: 0 passed, 1 error, 2 unscored reps (run again to resume), 3 baseline out of date, 4 a score dropped.

**Amended (2026-11-18, M7 Step 4):** `release.yml` runs on a `v*` tag push. A `build` job (`contents: read`, no
secrets) refuses a tag that isn't `vX.Y.Z` or whose commit isn't on `main`, runs the free `gate-check` (so
`--no-verify` on the push skips the hook but not this), builds with warnings as errors, runs the recorded tests, packs
the tool with the tag's version (`-p:Version`; the csproj holds `0.0.0-dev` for local builds, so a stale version can't
ship), installs the package into a temp tool path and checks its version, data folders and one free command
(`scripts/test-tool-package.ps1`, also run by `ci.yml` on every PR), and builds the notes from the milestone's
`(done, vX.Y.Z)` section in `docs/plan.md` and its learning-log entry (`scripts/release-notes.ps1`; free and
deterministic, from texts reviewed in the close PR; checked first, and by `.githooks/pre-push` next to `gate-check`).
The build runs once with the tag's version and the pack uses those tested binaries (`--no-build`); the package is
installed from the local folder only, never nuget.org, where anyone could publish the same id and version. A `release` job (`contents: write`, no checkout, nothing from the
repo run) creates the GitHub release with `gh` from the build job's files. `workflow_dispatch` is a dry run of the build
job. No package registry yet: the private repo can't usefully publish, and a nuget.org push can't be taken back (only
unlisted); nuget.org (with trusted publishing) waits until the repo is public. Claude-drafted notes, the PyPI package,
the container image and SBOM/signing stay planned. Action pinning by SHA and a limits check over all workflows are
Step 5.

**Amended (2026-11-18, M7 Step 5):** The review authenticates by Workload Identity Federation instead of a stored key:
the `review` job gets `id-token: write`, its claude step fetches GitHub's OIDC token for the audience
`https://api.anthropic.com` into a file outside the checkout and the review folder (the file tools can't reach it), and
Claude Code exchanges it for a short-lived Anthropic token under a Console federation rule that matches only the
subject `repo:<owner>/huddlefield:environment:claude-review`; the file is removed after the call, any key, auth token or
profile variable is unset first (each would override federation), and JWT-shaped text is redacted from the comment
like `sk-ant-` keys. The rule and organization ids are non-secret environment variables; until they are set the review
skips with a notice, as before. `CLAUDE_CI_API_KEY` is retired before it was ever set, so CI holds no stored secret;
the CI eval gate, when it comes, gets its own rule on environment `evals`, and nuget.org trusted publishing follows the
same pattern. Gain: nothing long-lived to leak or rotate, and a token minted for this rule is useless after 15 minutes
and outside this environment. Cost: the job can mint OIDC tokens (only for this repo's identity, and only it can), and
Claude Code's federation path under `-p --restricted` is proven only by the first paid run. Bedrock, Vertex and Foundry
stay rejected (a cloud account for no gain now that the Claude API federates directly). All workflows: `permissions: {}`
at the top and a scope list per job; write scopes only for the review's `id-token`, the `post` job's `pull-requests`
and the release job's `contents`; every action GitHub-owned and pinned to a full commit SHA with its version as a
comment; every checkout with `persist-credentials: false`; no `pull_request_target` or `workflow_run`; no `${{ }}` inside
a `run:` script. `scripts/check-workflows.ps1` checks these on every PR (`scripts/check-workflows.tests.ps1` checks
that loosened copies fail), and the repository settings enforce the pinning and GitHub-owned actions server-side.
Dependabot proposes one grouped pin update a month. `docs/ci-secrets.md` is the audit table: every credential, the job
that holds it and why, the federation rule's setup, and a history scan for key-shaped text (none found). Alternatives:
a stored key (long-lived, manual rotation); the script without the repository settings (a PR could loosen both the
workflow and the script); a third-party secret scanner such as gitleaks (a non-GitHub action, against the pinning rule;
GitHub secret scanning with push protection comes when the repo goes public).

**Amended (2026-11-18, M7 close):** `gate-check` still passes on the prompt-file hash alone, but it now warns when
`src/Huddlefield.Llm`, `src/Huddlefield.Core` or `src/Huddlefield.Privacy` (calls, chunking and validation, redaction)
changed between the record's commit and the working tree (or when that commit isn't in the
checkout). Gain: a change to how prompts are built or answers checked is visible before a tag, at no cost. Cost: a
warning can be ignored. Alternatives: hashing that code too (every change there would need a ~$1.30 gate run
before the next tag) or keeping it silent (an unmeasured prompt change ships unnoticed). `scripts/eval-gate.ps1` runs
`gate --preflight` (free: baseline match, clean tree) before the paid lens tests, so a refusal costs nothing.
`scripts/check-workflows.ps1` now reads the trigger in any form (`on: x`, `on: [x]`), keeps `#` lines inside block
scalars, fails on a job key or permission line it can't read, and refuses `actions/github-script`. The `claude-review`
environment has no branch or reviewer rule, so a same-repo PR can edit the workflow and its check scripts together;
accepted while the review is dormant, and to settle before it is enabled (plan todo).

**Amended (2026-12-23, M8 Step 6b):** The repo goes public (ADR 0018), so "private with one developer" and "forks aren't
expected" above no longer hold. The limits don't change, because they never relied on privacy. `ci.yml` runs on
`pull_request` with a `contents: read` token and names no secret, so a fork's code gets a throwaway runner and nothing
to steal. `claude-review.yml` skips forks, but that `if` is not the guard: a `pull_request` run uses the head's workflow
file, so a fork can edit it. The guard is GitHub's: a fork PR's token is cut to read-only whatever the workflow asks
for (so no `id-token: write`, no OIDC token and no model call) and it gets no secrets. GitHub offers the setting that
sends write tokens to fork PRs to private repositories only, so it can't loosen this. `pull_request_target` stays
banned: a fork PR would then run beside write scopes. New repositories also put their numeric ids in the OIDC
subject, so the federation rule's match changes (`docs/ci-secrets.md`). Step 6c adds what a
public repo makes available: a `main` ruleset (PR and green CI, enforced by GitHub, with `.githooks/pre-push` as the
local second guard), approval before a first-time contributor's workflows run, and secret scanning with push
protection. Gain: outside PRs get the same CI as ours. Cost: a maintainer must read a newcomer's workflow and script
changes before approving the run, and fork PRs get no Claude review in CI. Alternative: reviewing forks from a
privileged `workflow_run`, which hands untrusted input to a job with credentials.

**Amended (2026-12-23, M8 Step 6c):** The settings chosen for the public repo; `docs/ci-secrets.md` lists them.

| Choice | Option | Gain | Cost |
| --- | --- | --- | --- |
| `main` ruleset | **A PR, the CI jobs and `dco` required; 0 approvals; merge commits only; no force push, deletion or bypass (chosen)** | GitHub enforces the rule for everyone, and signed-off commits reach `main` unchanged | A broken CI blocks the maintainer too; renaming a CI job means editing the ruleset |
| `main` ruleset | The same with 1 approval | A second reader | One maintainer can't approve their own PR, so nothing merges |
| Fork PR runs | **Approval for first-time contributors (chosen)** | Little friction | Someone with one merged PR runs CI unapproved, with a read-only token and no secrets |
| Fork PR runs | Approval for every outside contributor | Every run is read first | A click for each push |

The `dco` job (`scripts/check-dco.ps1`, ADR 0018) runs the pull request's own copy of the script and workflow, so an
outside PR could loosen it, like the other checks: read changes to `.github/` and `scripts/` before merging.

**Amended (2026-12-31, M8 Step 6d):** `release.yml` gets two jobs that run nothing from the repo. `attest` signs build
provenance for the seven release files before `release` uploads them. `publish` runs last and pushes the same `.nupkg` to
nuget.org by trusted publishing, so CI still holds no stored secret.

| Choice | Option | Gain | Cost |
| --- | --- | --- | --- |
| Getting the key | **A short script in the job (chosen)** | Only GitHub-owned actions, as the repository settings enforce | We maintain it, and it runs for real only on a tag |
| Getting the key | The `NuGet/login` action | nuget.org's own documented way | Another publisher's code beside the OIDC token, and an exception in the settings and `check-workflows.ps1` |
| Before the push | **An approval in environment `nuget` (chosen)** | A last look, as a version can't be replaced or deleted, only unlisted | A click per release, within 7 days |
| Before the push | Automatic after the tag | Nothing to remember | A wrong tag is public at once |

If `publish` fails, the GitHub release stands; use "Re-run failed jobs" within 7 days ("Re-run all jobs" stops at the release
that already exists). The push has no `--skip-duplicate`, which would show a refused push as a success.
`check-workflows.ps1` refuses a checkout, repo code or a run without a tag in `attest`, `release` and `publish`.
