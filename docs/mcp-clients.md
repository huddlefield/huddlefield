# Using Huddlefield from Claude Code and Claude Desktop

`huddlefield mcp` serves one team's workspace to a Claude app over stdio: four free, read-only tools
(`list_sessions`, `get_session_metrics`, `get_findings`, `compare_sessions`), the `lens://` and `playbook://`
resources and a `debrief` prompt. It returns pseudonyms (P3) and numbers only, and checks consent on every call
(ADR 0013). Analysis, people and consent stay in the CLI.

> Which Claude plan: with real people's results, connect only a Claude app on a business plan (Claude Team or
> Enterprise) or the API, both under Anthropic's commercial terms. A personal Free, Pro or Max plan is under consumer
> terms, which the consent form doesn't cover (template v4 says so; [coach guide](guide/coach-guide.md)).

> Real people: only with consent on template v2 or later (v4, the current form, is recommended), which tells people that their stored numbers and codes
> reach the coach's Claude app and that a withdrawal can't recall what it already received. The server shows nobody
> whose newest consent is on v1 or names no template (an older verbal or attested record): re-collect it with
> `consent record`, `consent verbal` or `consent attest`, each with `--template v4` (v2 is still accepted here; `huddlefield ask` needs v4, ADR 0020); the template is
> required, so an old form or agreement can't pick up the new wording by default (ADR 0013, amended in M7 Step 0). A try-out store made before that step shows nobody: rebuild it with
> `pwsh -NoProfile -File scripts/new-tryout-store.ps1 -Force`.

## The one rule for every client: the store's folder is off limits

The server enforces consent, but the SQLite file itself holds names, aliases and consent records. A Claude app that can
read the file directly goes around every check. So each client must be unable to read the store's folder:
`~/.huddlefield/` (the default store) and, in this repo, `./.huddlefield/` (the try-out store). The CLI and the MCP server
are the only ways in.

## Claude Code

### In this repo

`.mcp.json` registers the server as `huddlefield`. It runs the built CLI (`dotnet run --no-build`) with paths relative to
the repo root, so start Claude Code there, and build first:

```powershell
dotnet build
pwsh -NoProfile -File scripts/new-tryout-store.ps1          # free: three synthetic meetings, metrics only
pwsh -NoProfile -File scripts/new-tryout-store.ps1 -Force -Lens action-modes   # paid: adds action-modes findings (2 calls)
claude                                                      # approve the "huddlefield" server once when asked
```

The seed script writes only inside `.huddlefield/` (its `-Store` refuses any other path), and `-Force` removes only that
store's files. By default the server serves the team `tryout` from `.huddlefield/tryout.db`. To point it at another
workspace, set `HUDDLEFIELD_TEAM` and `HUDDLEFIELD_DB` before starting Claude Code (both are expanded in `.mcp.json`).
Keep real stores under `~/.huddlefield/`: a store anywhere else is not covered by the deny rules below, so add
`Read(...)` and `Edit(...)` rules for its folder to `~/.claude/settings.json` first. Never put a real store in
`./.huddlefield/`: the CLI runs there without a prompt (synthetic data only), and its output prints names.

`.claude/settings.json` denies the store's folders (`~/.huddlefield/`, `./.huddlefield/`) to Claude Code's `Read` and
`Edit` tools, and `sqlite3` to Bash; `Read` rules also cover Grep and Glob. CI checks that these rules and `.mcp.json`
stay in place.

### Outside this repo

Add the server at user scope with the installed tool, and copy the `~/.huddlefield` deny rules from this repo's
`.claude/settings.json` (`Read(~/.huddlefield/**)`, `Edit(~/.huddlefield/**)`, `Bash(sqlite3 *)`) into
`~/.claude/settings.json`, so no Claude Code session on the machine can read the store:

```powershell
dotnet pack src/Huddlefield.Cli -c Release                  # writes the package to artifacts/
dotnet tool install --global Huddlefield --add-source artifacts
claude mcp add --scope user huddlefield -- huddlefield mcp --team <team>
```

## Claude Desktop

Open **Settings → Developer → Edit Config** and add the server to `claude_desktop_config.json`
(usually `%APPDATA%\Claude\claude_desktop_config.json`). Desktop doesn't start in the repo, so use the installed tool
(above) or absolute paths:

```json
{
  "mcpServers": {
    "huddlefield": {
      "command": "huddlefield",
      "args": ["mcp", "--team", "<team>"]
    }
  }
}
```

Without the installed tool: `"command": "dotnet"`, `"args": ["C:\\path\\to\\Huddlefield.Cli.dll", "mcp", "--team", "<team>"]`.
Restart Claude Desktop after the change; the tools appear under the server's name.

Claude Desktop has no deny list. It reaches local files only through folders you grant (the Filesystem extension, or
a folder you pick for a Claude Code or Cowork session). **Never grant `~/.huddlefield`, your home folder or any folder
above the store.** If you grant a parent folder by mistake, remove it before using the Huddlefield server.

## What remains outside the server's control

- **Shell commands.** Claude Code's Bash tool could still read the file with a generic command (`Get-Content`,
  `type`). Pattern rules can't list every one, and native Windows has no command sandbox. Don't add broad Bash allow
  rules, and decline any command that touches `.huddlefield`. The Python assistant (M6 Step 6) has no shell at all.
- **CLI output.** The CLI is for the coach and prints names (`analyze`, `trend`, `people list`). In this repo it runs
  without a prompt only with `--db .huddlefield/...` (synthetic data) and no `..`, second `--db` or quoted value (a
  quoted value could hide the `--db` text); against a real store Claude Code asks first, and
  declining keeps the names out of the conversation. CI fails if a broader CLI allow rule appears.
- **What you type.** A name you write into your own prompt goes to the model; the server never adds one. Map
  pseudonyms to names locally with `huddlefield people list --team <team>`.

## Try-out (M6 Step 5)

The try-out store (`scripts/new-tryout-store.ps1`) holds three synthetic meetings that cover each consent path:

| Meeting | Who | What Claude sees |
| --- | --- | --- |
| 2026-10-01 | Dana, Sam, Priya | metrics; no findings (too short for action-modes) |
| 2026-10-08 | plus Kai, who later narrowed consent to `group` | metrics with Kai as `anon-1`; findings not about Kai |
| 2026-10-15 | Dana, Sam, Priya and Lee, who later withdrew | metrics withheld (`consent`); findings not about Lee |

Questions worth asking: which meetings exist; how one person's share changed (by name, then by pseudonym); what
action-modes found in a meeting; why a meeting's numbers are missing; what someone said (there is no text); a debrief of
one meeting.
