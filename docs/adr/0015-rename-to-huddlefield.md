# 0015 — Rename ConvoLens to Huddlefield before the public release

**Status:** Accepted (2026-11-19). Formerly ConvoLens: every earlier ADR, plan and learning-log entry now uses the new name.

**Context:** M8 makes the project public. The old name, ConvoLens, was already in use by others: the GitHub org
`convolens` belongs to another AI company, ELAV8 sells a "CONVOLENS" conversation app, and Contemporary Leadership
Advisors used "ConvoLens" for a Bales-based meeting tool. Huddlefield is not affiliated with any of them. A public
release under that name would confuse people and search. On 2026-11-18 "Huddlefield" was free on
GitHub, nuget.org, PyPI, huddlefield.com, huddlefield.app and (2026-11-19) huddlefield.ai, with no products found under
it. Nothing is public yet and no real person's data or signed consent form exists ("not for real people's data").

**Decision:** Rename everything at once, in one PR, with no fallback to the old names: folders, project and solution
files, namespaces, the dotnet tool (`PackageId` Huddlefield, command `huddlefield`), the MCP server name (tool ids
`mcp__huddlefield__*`), the Python package `huddlefield_assistant`, the env vars (`HUDDLEFIELD_ANTHROPIC_API_KEY`,
`HUDDLEFIELD_DB`, `HUDDLEFIELD_TEAM`, `HUDDLEFIELD_LIVE_TESTS`, `HUDDLEFIELD_RECORD_FIXTURES`), the store folders
(`~/.huddlefield/`, `.huddlefield/tryout.db`) and the history docs. Consent templates v1 and v2 are edited in place as a
one-time exception to "never edited once used", because no real person ever signed one; the pinned v1 hash test
records the new hash. Lens and playbook schema titles change too, so the eval gate's input hash changes and one paid
gate run is needed before the next tag. The deny rules for the old `.convolens` folders stay in
`.claude/settings.json` and `.gitignore` until the user deletes those folders.

**Alternatives considered:**
- Keep ConvoLens: name conflicts with three existing users of it, one of them in the same field.
- Rolefield (runner-up): `.com` taken.
- ConvoScope, SpeechCheck: taken or descriptive; "speech" suggests voice analysis, which rule 7 excludes.
- Add consent template v3 instead of editing v1/v2: keeps the rule strict, but ships two forms with a dead name and
  `--template v3` everywhere, for no signer's benefit.
- Leave history docs unchanged: honest record, but release notes come from the learning log and would mix two names.
- Fall back to `CONVOLENS_*` env vars and `~/.convolens/`: no users to migrate (YAGNI).

**Consequences:** One name everywhere in the public repo. The developer sets the new env var and drops the old one;
old local stores under `.convolens` are not read and can be deleted. The next tag needs a paid gate run. The consent-template
rule is strict again from here on: the next wording change is v3.

**Update 2026-11-27:** the old `.convolens` folders and `CONVOLENS_ANTHROPIC_API_KEY` are deleted, so their deny rules,
ignore entry, CI checks and the assistant's clearing of the old key are removed; the migration guard is back to new files only.

**Exam link:** Claude Code configuration and workflows — make a repo-wide change with one asserted script and keep
deny rules and their checks in step, so the agent's guardrails survive the rename.
