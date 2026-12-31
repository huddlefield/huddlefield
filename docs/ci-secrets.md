# CI credentials audit

Every credential a GitHub Actions run can hold, who reads it and why (ADR 0014, M7 Step 5). `scripts/check-workflows.ps1`
enforces the workflow side of this table on every PR. Change the table, the script and its tests in the same PR.

Last checked: 2026-12-31.

## Stored secrets

None. The repository and its environments hold no secret (`gh secret list` and `gh secret list --env claude-review` are
empty; `nuget` is to hold none either), and `check-workflows.ps1` fails any workflow that names `secrets`.

## Per-job credentials

| Workflow / job | Job token (`GITHUB_TOKEN`) | Other credential | Why |
|---|---|---|---|
| `ci.yml` / `build` | `contents: read`, not kept in `.git/config` | none | checkout; builds and runs PR code, a fork's too, so nothing more |
| `ci.yml` / `dco` | `contents: read`, not kept | none | checkout with full history; reads the PR's commit messages |
| `claude-review.yml` / `review` | `contents: read`, not kept | GitHub OIDC token (`id-token: write`), audience `https://api.anthropic.com`, exchanged by Claude Code for a short-lived Anthropic token | the only job that calls a model; runs with the PR's diff as untrusted input, so no write scope and no stored key |
| `claude-review.yml` / `post` | `pull-requests: write`, used by `gh` | none | posts one comment; no checkout, no repository code, no API access |
| `release.yml` / `build` | `contents: read`, not kept | none | runs the repo's code (gate-check, build, tests, pack) |
| `release.yml` / `downloads` | `contents: read`, not kept | none | runs the repo's code (builds and checks the six downloads) |
| `release.yml` / `attest` | `attestations: write`, used by `actions/attest` | GitHub OIDC token (`id-token: write`), exchanged with Sigstore for a short-lived signing certificate | signs where the release files were built; no checkout, runs nothing from the repo |
| `release.yml` / `release` | `contents: write`, used by `gh` | none | creates the GitHub release; no checkout, runs nothing from the repo |
| `release.yml` / `publish` | none | GitHub OIDC token (`id-token: write`), audience `https://www.nuget.org`, exchanged for a nuget.org key that works for an hour | pushes the package; environment `nuget`, so only after an approval; no checkout, runs nothing from the repo |

Top-level `permissions: {}` in every workflow, so a new job starts with no scope until it names one.

## Environment variables (not secret)

| Name | Where | What |
|---|---|---|
| `ANTHROPIC_FEDERATION_RULE_ID` | environment `claude-review` (variable) | the Console federation rule the review's OIDC token is exchanged under |
| `ANTHROPIC_ORGANIZATION_ID` | environment `claude-review` (variable) | the Anthropic organization of that rule |

Not set yet, so the review skips with a notice (dormant, `docs/plan.md` M7 Step 2 todo).

## The federation rule (set up when the review is enabled)

In the Console (Settings, Workload identity, Connect workload, GitHub Actions), in workspace `huddlefield-ci`
($40/month spend limit):

- Issuer `https://token.actions.githubusercontent.com`, JWKS by discovery.
- Rule match: `subject_prefix` exactly the subject GitHub issues for environment `claude-review`. Repositories created
  after 2026-07-15 have the owner and repository ids in it, so for the org repo expect
  `repo:huddlefield@<owner id>/huddlefield@<repo id>:environment:claude-review`; check it against a real token when
  setting the rule (https://docs.github.com/en/actions/reference/security/oidc) (no `*`: other environments,
  branches and pull request subjects don't match), `audience` `https://api.anthropic.com`, claims
  `repository_owner: <owner>` and `event_name: pull_request`.
- Target: a service account used for this rule only; scope `workspace:developer`; `token_lifetime_seconds` 900
  (the review job's 10-minute timeout, plus margin).
- Then set the two variables above in environment `claude-review`, and do a first labelled run (paid; ask first).

Revoking: delete the rule or the service account in the Console. Nothing in GitHub needs rotating.

## The nuget.org policy (trusted publishing)

On nuget.org (username, Trusted Publishing), active since 2026-12-31:

- Package owner: the organization `huddlefield`. Created by the profile in `NUGET_USER` (`release.yml`): the exchange needs
  the creator's name, not the owner's, and the policy stops working if that person leaves the organization.
- Repository owner `huddlefield`, repository `huddlefield`, workflow file `release.yml`, environment `nuget`. A job
  without that environment, such as `attest`, can't get a key.

GitHub environment `nuget`: the maintainer's approval before each run, and `v*` tags only. Create it before the first tag:
GitHub makes a missing environment by itself, with no protection. Check it with
`gh api repos/<owner>/<repo>/environments/nuget` (and `/deployment-branch-policies`).

Revoking: delete the policy on nuget.org. Nothing in GitHub needs rotating.

## Outside CI

| Credential | Where | Reaches CI? |
|---|---|---|
| `HUDDLEFIELD_ANTHROPIC_API_KEY` | the coach's user environment; the app, live tests and evals | never; the live tests and evals run locally only (ADR 0014, Step 3 amendment) |
| `ANTHROPIC_API_KEY` | not used by the app (kept for Claude Code's own login choice) | never; the review step unsets it, as it would override federation |
| nuget.org | the maintainer's own sign-in, with two-factor; no API key exists | never; `publish` gets its own short-lived key (above) |
| eval gate in CI | none (deferred todo) | when it comes: its own federation rule on environment `evals`, not a key |

## Repository settings

They belong to a repository, so set and check them again in a new one: `gh api repos/<owner>/<repo>/actions/permissions`
(and `/workflow`, `/selected-actions`, `/fork-pr-contributor-approval`), `/rulesets`, `/private-vulnerability-reporting`
and `security_and_analysis` on the repository itself. Last checked: 2026-12-30, every row, right after this repo went
public (M8 Step 6c).

| Setting | Value | Why |
|---|---|---|
| Default workflow token | read (set) | a job without `permissions:` gets no write scope |
| Actions may approve pull requests | off (set) | a workflow can't approve its own changes |
| Allowed actions | GitHub-owned only, no verified creators or patterns (set) | every action in use is `actions/*` |
| Require actions pinned to a full SHA | on (set) | GitHub refuses a tag reference even if the script were loosened |
| Fork PR runs | approval for first-time contributors | a maintainer reads a newcomer's workflow and script changes first |
| Ruleset on `main` | PR required (0 approvals, merge commits only); no force push or deletion; no bypass | changes reach `main` only with green CI (ADR 0014). GitHub added `require_extra_approval_for_unattributed_changes` (on) by itself; if it ever blocks the only maintainer, look there first |
| Required checks | `build (windows-latest)`, `build (ubuntu-latest)`, `dco` | by job name: after a rename, edit the ruleset, or every PR waits for a check that never runs |
| Secret scanning and push protection | on | GitHub refuses a push that holds a known key format |
| Private vulnerability reporting | on | `SECURITY.md` sends reports there |

GitHub now refuses an unpinned or non-GitHub action itself, so a PR that loosens both a workflow and
`check-workflows.ps1` still can't run one.

Dependabot (`.github/dependabot.yml`) proposes one grouped pin update a month; its runs have no secrets to read.

## History scan

2026-11-18, in the private repo this one started from: the patches of all 188 commits on all refs (`git log --all -p | grep -cE`; the bare prefix `sk-ant-`, as
written in docs and checks, matches, so the patterns work): no key-shaped text for Anthropic (`sk-ant-`), GitHub
(`ghp_`, `gho_`, `ghu_`, `ghs_`, `ghr_`, `github_pat_`), AWS (`AKIA`), Slack (`xox?-`), JWTs or private-key blocks.
The public repo starts from one commit. 2026-12-30, before it went public: all its branches and pull request refs, the pull
request texts and the CI logs, for the same kinds of key plus email addresses and local paths; nothing private found. GitHub
secret scanning covers it from there (Repository settings, above).
