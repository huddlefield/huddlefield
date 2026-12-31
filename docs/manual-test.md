# Manual test before the first public release (M8 Step 5)

A docs-first run on Windows, macOS and Linux. Follow the guides **word for word**, as a new coach would, and write
down every place where the docs and what happens disagree: a missing step, a wrong command, a confusing message, a
warning the docs don't mention. Don't fix things on the fly; note them, then work around them.

Everything here is free unless marked **paid**. Use only the synthetic `samples/*.vtt`.

## 0. Get the files (once, on the dev machine)

The release workflow's dry run builds what a release ships without releasing anything. Its downloads job runs even
while the gate check stops the build job, and keeps the archives for 7 days.

```powershell
gh workflow run release.yml --ref main
gh run list --workflow release.yml --limit 1          # note the run id; wait until the downloads jobs are green
gh run download <run-id> --pattern 'downloads-*' --dir dryrun
```

There is one artifact per OS (`downloads-win-x64`, `downloads-linux-x64`, `downloads-osx-arm64`), each with that OS's
x64 and arm64 archives. A dry run has no `SHA256SUMS` (the release job makes it), so write one next to the
archives to practise the check:

```powershell
$lines = Get-ChildItem dryrun -Recurse -Include *.zip, *.tar.gz | ForEach-Object {
  "$((Get-FileHash $_ -Algorithm SHA256).Hash.ToLower())  $($_.Name)" }
($lines -join "`n") + "`n" | Set-Content dryrun/SHA256SUMS -NoNewline   # LF, like the release's file
```

`dryrun/` is in `.gitignore`, so the archives stay out of commits.

`huddlefield totals` needs three meetings of five people, and no sample has five speakers. Make three synthetic ones:

```powershell
$five = "Ana Reyes", "Ben Fox", "Cleo Marsh", "Dev Rao", "Eli Stone"
foreach ($day in "2026-12-02", "2026-12-09", "2026-12-16") {
  $cues = 0..14 | ForEach-Object {
    $start = [timespan]::FromSeconds(10 * $_); $end = $start + [timespan]::FromSeconds(8)
    "$($start.ToString('hh\:mm\:ss')).000 --> $($end.ToString('hh\:mm\:ss')).000`n<v $($five[$_ % 5])>Shall we do item $_ of $day next?`n" }
  "WEBVTT`n`n" + ($cues -join "`n") | Set-Content "dryrun/five-$day.vtt"
}
```

Copy the archive for each machine, `SHA256SUMS`, `samples/` and the three `five-*.vtt` files to that machine. On WSL, use a folder in
the Linux file system (`~/huddlefield-test`), not `/mnt/c`.

| Machine | Archive |
| --- | --- |
| Windows | `huddlefield-0.0.0-dryrun-win-x64.zip` |
| Mac (Apple Silicon or Intel) | `huddlefield-0.0.0-dryrun-osx-arm64.tar.gz` or `-osx-x64.tar.gz` |
| WSL Ubuntu | `huddlefield-0.0.0-dryrun-linux-x64.tar.gz` (`-linux-arm64` on an Arm PC) |

## 1. On each machine

Start from a fresh shell, with no `huddlefield` on the PATH and no `~/.huddlefield/` folder.

1. [Install](guide/install.md): check the download against `SHA256SUMS`, unpack, put it on the PATH, and get past
   the first-run warning (SmartScreen on Windows, quarantine on macOS). `huddlefield --help` shows the intended use.
2. [Get started](guide/get-started.md), steps 2–6, with the practice store. On macOS and Linux use the bash or zsh
   forms the guide describes. Check that the report's footer shows the intended use and each person's consent.
3. Trends: analyse `samples/team-sync-week2.vtt` as the guide's "Next" says. `analyze` stops and lists the commands
   for Kai Moreno; run them, analyse again, then `huddlefield trend person "Dana Lee" --team demo --db <db>`.
4. The long meeting: `huddlefield analyze team-planning-long.vtt --team demo --date 2026-11-27 --db <db>`, no lens.
   The report covers four speakers over 25 minutes, and "Across sessions" appears for people with earlier sessions.
5. MCP: connect Claude Code or Claude Desktop to the practice store, following
   [Using Huddlefield from Claude apps](mcp-clients.md) (outside this repo), including the deny rules. Ask
   which sessions exist and what the metrics are for one. Answers show pseudonyms only, never names.
6. Questions: `huddlefield ask --check-only --team demo --db <db>` says it is ready (it doesn't check the API key).
   A real question is **paid**: ask first.
7. Team averages ([coach guide](guide/coach-guide.md#share-team-averages)), in a second workspace of the practice store.
   In bash or zsh, change the loops as get-started step 3 shows:

   ```powershell
   huddlefield workspace init five --db $db
   foreach ($p in "Ana Reyes", "Ben Fox", "Cleo Marsh", "Dev Rao", "Eli Stone") {
     huddlefield people new $p --team five --db $db
     huddlefield consent verbal --person $p --team five --scopes group,share_totals `
       --statement "Practice run with invented speakers." --template v4 --db $db
   }
   foreach ($day in "2026-12-02", "2026-12-09", "2026-12-16") {
     huddlefield analyze "five-$day.vtt" --team five --date $day --db $db
   }
   huddlefield totals --team five --from 2026-12-01 --to 2026-12-20 --db $db > team-averages.md
   ```

   - The screen lists the three meetings that count. `team-averages.md` holds only the report: a 2-minute average length,
     60.8 turns, 0.0 interruptions and 60.8 questions per 10 minutes; no names, codes or meeting dates.
   - With `--from 2026-12-02` the screen warns that the period starts or ends on the day of a meeting.
   - `huddlefield totals --team demo --from 2026-11-01 --to <today> --db $db` prints no report: every meeting has fewer than
     5 people, and nobody agreed to `share_totals`.
   - `consent verbal` with `share_totals` and `--template v3` is refused, and so is `consent attest` with `share_totals`.
   - Record Eli Stone's consent again with `--scopes group` only, then run `totals` for team `five` again: no report, and all
     three meetings are left out because of that one person.
8. Consent withdrawal (after MCP and `ask`: it blocks every meeting the person is in): follow the
   [coach guide's](guide/coach-guide.md#withdrawal) steps for one person. Then `analyze` one of their meetings again:
   it refuses the whole meeting. `trend person` refuses them, and other people's trends keep every session.
9. [Uninstall](guide/install.md#uninstall), and check that nothing is left beyond what the guide says.

Optional, **paid** (ask first, on one machine only): `--lens action-modes --lens interaction-field --lens reply-relations`
on the long meeting (first link the speakers and record `pairs` consent). Each lens goes in three parts. This measures the
150-utterance chunk size on a long meeting (the M4 Step 7 todo).

## 2. Findings

One row per finding. "Where" is the guide and section, or the command.

Step numbers are the ones at the time of the runs: withdrawal was step 7 and uninstall step 8, before team averages became
step 7. Step 6 then tested the Python assistant, which releases no longer ship (ADR 0019), so findings about it are marked
**outdated**: nothing to fix for the release. No recorded run covers today's steps 6 and 7.

| OS | Step | Where | What happened | What the docs say | Severity (blocker, confusing, nit) |
| --- | --- | --- | --- | --- | --- |
| Windows | 3 | `analyze` stop for an unlinked label | The `people new` command it lists has no `--db`; copied as shown, it writes to the default store, not the practice one | Get-started: "`analyze` stops and lists the commands to run" | confusing; fixed: suggested commands name the store with `--db` when it isn't the default one |
| Windows | 3 | Same stop message | It adds `--name "<real name>"` without saying whether it's needed | Get-started step 4 never uses `--name` | nit |
| Windows | 3 | Get-started "Next", week 2 | `analyze` stops twice, first to link Kai, then for consent; the consent hint is generic (no `--scopes`, `--template`, `--db`) | Kai "needs `people new` and consent first"; "lists the commands to run" | confusing; partly fixed: the consent hint now has `--db` |
| Windows | 3 | Get-started "Next"; this file, step 3 | Week 2 has no `--date`, so it is stored as today, without a notice | No date given | confusing |
| Windows | 4 | This file, step 4 | The long meeting (`--date 2026-11-27`) sorts before week 2 (today), so its "Across sessions" describes week 2: Sam's "12 %" is week 2's, not this meeting's 24 % | "Across sessions appears for people with earlier sessions" | confusing |
| Windows | 5 | This file, steps 5 and 6 (old numbers) | Withdrawal comes before MCP and Sam is in every session, so `get_session_metrics` refuses every meeting. Checked over stdio (no app): 4 tools, no names in any output | "Ask … what the metrics are for one" | blocker; fixed: MCP and the assistant now come before the withdrawal |
| Windows | 5 | MCP consent refusal | It says the coach can see the meeting in the CLI report, which the CLI then refuses (the withdrawal row) | – | nit |
| Windows | 6 | Install guide, "The assistant" | No pipx on a fresh Windows; installed with `py -3.12 -m pip install --user pipx` and `pipx ensurepath` | Assumes pipx | confusing; **outdated**: no pipx needed |
| Windows | 6 | `huddlefield-assistant --help` | Its usage line shows `python -m huddlefield_assistant …`, not the installed command; `--db` and `--check-only` are only in `--help` | Install guide shows `--team` and a question only | nit; **outdated** |
| Windows | 7 | Coach guide, Withdrawal; this file, step 7 (was 5) | After one person withdraws, `analyze` refuses the whole meeting, so there is no report to check; its hint suggests recording consent again | "analyse again and check what the report leaves out" (now corrected in step 7); the guide doesn't say the meeting is refused for everyone | confusing |
| Windows | 8 | Install guide, Uninstall | Left: the practice store `~/huddlefield-practice.db`, the consent form and reports redirected to files (names, in real use), and pipx itself | "Your stored data stays in `~/.huddlefield/`" | confusing; the pipx part is **outdated** |
| WSL | 1 | Install guide, 2. Unpack | `ln -s … ~/.local/bin/huddlefield` fails ("No such file or directory"): a fresh Ubuntu has no `~/.local/bin`. After `mkdir -p ~/.local/bin` it is on the PATH only in a new login shell | "`~/.local/bin` on your PATH" | confusing; fixed: the guide creates `~/.local/bin` and says when it reaches the PATH |
| WSL | 1 | `huddlefield --help` | Aborts at once: "Couldn't find a valid ICU package installed on the system". A fresh Ubuntu 26.04 has no libicu; CI's Ubuntu runner has it, so the smoke test can't see this. Works after `sudo apt install libicu78`, or with `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` (steps 1–5 ran that way, name matching included) | "Linux shows no warning"; the downloads "Need: nothing else" | blocker; fixed: the guide says Linux needs ICU and not to set the variable. Without ICU, accent folding fails ("Jose" stayed in the text for José), so `analyze` now refuses with that advice, and redaction refuses too; CI runs those tests and the smoke test without ICU |
| WSL | 5 | `get_session_metrics` | Shares and seconds are unrounded (`0.37723993483825935`, `1289.100000000002`), as the synthesis input was before M8 Step 5 | – | nit |
| WSL | 5 | `huddlefield mcp`, stdin closed | Requests not yet answered when stdin closes get no answer, so piped requests return nothing. Real clients keep stdin open | "serves … until stdin closes" | nit |
| WSL | 6 | Install guide, "The assistant" | Ubuntu 26.04 has Python 3.14 only, no pipx (`sudo apt install pipx`; PEP 668 blocks `pip install --user`). `pipx install --python 3.12` fails; with `--fetch-missing-python` pipx downloads 3.12.16, which dies with "Illegal instruction" on this pre-AVX2 CPU. Installed on 3.14 with `--pip-args=--ignore-requires-python`: `--check-only` passes | "Needs: Python 3.12, pipx" | confusing; fixed: the assistant allows 3.12 or later, and the guide's `pipx install ./…whl` installs it on 3.14. Now **outdated** |
| WSL | 7 | `trend person` after a withdrawal | Says the person "has no role_profile consent", not that they withdrew | – | nit |
| WSL | 8 | Install guide, Uninstall | As on Windows, plus the Python 3.12 pipx downloaded (in `~/.local/share/pipx/py/`) | – | nit; the Python part is **outdated** |

Windows run 2026-11-30, by Claude Code on the dev machine, from release dry run 46491934238. Not tested there: SmartScreen
(only from Explorer), a real Claude app over MCP, the report in a real terminal window (files are correct UTF-8).
Unpacked with `Expand-Archive` and put on PATH for the shell only, instead of Extract All and the Settings dialog.

WSL run 2026-12-23, by Claude Code, on Ubuntu 26.04.1 LTS (WSL 2, x86_64, an x86-64-v2 CPU), from the same dry run.
Steps 3, 4 and 7 behaved as on Windows; their findings are not repeated. Not tested there: a real Claude app over MCP
(none in WSL; checked over stdio, no names in any output) and a real assistant question on Python 3.14 (paid).

macOS: skipped (no Mac available). Untested by hand: Gatekeeper's quarantine and the `xattr` step in the install
guide, and `shasum` on macOS. CI starts the Apple Silicon build on every release (`test-download.ps1 -Smoke`);
the Intel build is built but not run. Run this test on a Mac when one is available.

Blockers are fixed before Step 6. The rest go into the Step 6 docs pass or `docs/plan.md`.
