# huddlefield-assistant (optional)

Ask open questions about a team's stored meetings, for example "How has P3's speaking share changed since March?".
The assistant runs the Claude Agent SDK and reaches Huddlefield **only** through `huddlefield mcp` (ADR 0002, ADR 0013).
Nothing in `src/` depends on it.

## What it may and may not do
- Agents: a coordinator that may only start two subagents, each in its own context. The **researcher** may call the
  four read-only Huddlefield MCP tools (`list_sessions`, `get_session_metrics`, `get_findings`, `compare_sessions`) and
  returns a summary; the **writer** has no tools and drafts the debrief from that summary. Only the summary and the
  draft reach the coordinator. All three use the `--model` you pick.
- No other built-in tools (files, shell, web), no other subagent type (`general-purpose` and the like), no subagent
  inside a subagent, no other MCP server, no settings, `CLAUDE.md` or Claude Code memory loaded, no MCP resources yet.
- Every other tool call is denied in code by a `PreToolUse` hook that checks which agent is calling, and
  `permission_mode="dontAsk"` denies anything not pre-approved without asking. There is no transcript-text opt-in.
- Before any model call it lists the server's tools and refuses to start if they aren't exactly those four.
- Claude sees people only as pseudonyms (P3) or per-result labels (anon-1); the server enforces consent per call.
- Names stay on your machine. The assistant asks `huddlefield people list` who each pseudonym is, changes full names,
  labels and the words in them in your question to pseudonyms, and puts names back into the printed answer (`--codes`
  leaves the pseudonyms in). People who agreed only to group patterns stay `anon-1`.
- It shows the coded question and sends it only when you press Enter. That line is your check for what code can't
  recognize: a misspelled name, or someone who isn't in the workspace. Nothing is sent if a name fits two people or the
  names can't be read. A name that is also a word needs its capital: "mark" stays a word, and it tells you so.
- After an answer you can ask a follow-up: a new paid run with its own limits that also gets the earlier coded questions
  and answers. They are kept in memory only, and forgotten if anyone's consent, name or pseudonym changes. The Agent
  SDK's transcript of the run is not saved.
- `--yes` sends one question without asking, for scripts; it also sends nothing if a word might be a name.

## Install and run (Python 3.12 or later; development uses 3.12)
```pwsh
cd assistant
py -3.12 -m venv .venv
.venv/Scripts/python -m pip install -e ".[test]"

# Free: check the server's tools against the allowlist (from the repo root, after `dotnet build`).
assistant/.venv/Scripts/python -m huddlefield_assistant --team tryout --db .huddlefield/tryout.db `
  --huddlefield "dotnet run --project src/Huddlefield.Cli --no-build --" --check-only

# Paid: one Agent SDK run per question. Needs HUDDLEFIELD_ANTHROPIC_API_KEY.
assistant/.venv/Scripts/python -m huddlefield_assistant --team tryout --db .huddlefield/tryout.db `
  --huddlefield "dotnet run --project src/Huddlefield.Cli --no-build --" "Which sessions had the most interruptions?"
```
`--model` takes a name from `lenses/models.json` (default `sonnet`); `--models` points at another copy of that file
(default: the copy installed with the package, or the repo's file in a checkout).
A question stops at 20 coordinator turns (the researcher at 12 and the writer at 3 per start) or $1.00 for the
whole run, whichever comes first; the cost is printed to stderr.
For the run, other Claude logins, endpoints and providers in your shell (`ANTHROPIC_AUTH_TOKEN`, `ANTHROPIC_BASE_URL`,
`CLAUDE_CODE_USE_BEDROCK`, …) are cleared, so only the Huddlefield key is used, and claude.ai connectors are off.

### From a release (M8 Step 3, ADR 0016)
Each GitHub release carries `huddlefield_assistant-<version>-py3-none-any.whl` (not on PyPI yet). Install it into
its own environment with Python 3.12 or later, e.g. `pipx install ./huddlefield_assistant-<version>-py3-none-any.whl`,
then run `huddlefield-assistant --team <team> "question"` with the `huddlefield` tool or download on your PATH. pip
fetches the dependencies, including the Agent SDK's bundled Claude Code binary (Anthropic's terms); the wheel holds only this
package, a copy of `lenses/models.json`, `LICENSE`, `NOTICE` and `THIRD-PARTY-NOTICES.md`. Build one locally (free):
`assistant/.venv/Scripts/python assistant/scripts/build_dist.py --out <dir> --smoke`.

## Tests
`pytest` (no model, no network; a stub MCP server stands in for `huddlefield mcp`), `ruff format --check .`,
`ruff check .`, `pip-audit --skip-editable`.

`tests/recordings/debrief.json` is one real run on the synthetic try-out store, replayed by `tests/test_replay.py`
(who called which tool, no denials, the printed answer). It predates the lens rename (ADR 0017): `kantor` was replaced
with `action-modes` in the file afterwards, so those words are not the model's own. To record it again (**paid**, ask first; about $0.15), from
the repo root after `dotnet build` and `pwsh -NoProfile -File scripts/new-tryout-store.ps1 -Force -Lens action-modes`:
`assistant/.venv/Scripts/python assistant/scripts/record_run.py`. It only runs on the try-out store, keeps the
conversation messages only (no system messages, which carry local paths), replaces model ids with their names, and
refuses to save if a try-out person's name appears.
