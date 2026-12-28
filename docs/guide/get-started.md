# Get started

This takes about 15 minutes and costs nothing. You install Huddlefield, set up a practice team in a scratch store,
record consent for its three invented speakers, and analyse a synthetic meeting. No model is called, so you need no
API key yet.

> **Intended use.** Huddlefield is for a coach's own team-development work with the team's agreement. It is not
> for hiring, promotion, pay, discipline, performance rating or any decision about a person.

## 1. Install

(There is no public release yet: until the first one, build from source, see the [developer guide](developer-guide.md).)

Download the archive for your computer from the GitHub release, check it, and put `huddlefield` on your PATH:
[Install](install.md). Then check that it runs:

```
huddlefield --help
```

## 2. Get the sample transcript

Download [`samples/team-sync.vtt`](../../samples/team-sync.vtt) from the repository. It is a synthetic, one-minute
WebVTT transcript with three invented speakers: Dana Lee, Sam Ortiz and Priya Nair.

## 3. Make a practice workspace

A workspace holds one team's people, consent records and stored results. Keep practice runs out of your real
store with `--db` (the default store is `~/.huddlefield/huddlefield.db`). The examples use PowerShell. In bash or
zsh, set `db=~/huddlefield-practice.db`, then write the loop in step 5 as
`for p in "Dana Lee" "Sam Ortiz" "Priya Nair"; do …; done` and use `\` instead of `` ` `` to continue a line.

```powershell
$db = "$HOME/huddlefield-practice.db"
huddlefield workspace init demo --db $db
```

## 4. Add the people

Huddlefield never guesses who is who. You link every speaker label in a transcript to a person, and each person
gets a pseudonym (P1, P2, …), which is the only name a model ever sees.

```powershell
huddlefield people new "Dana Lee" --team demo --db $db
huddlefield people new "Sam Ortiz" --team demo --db $db
huddlefield people new "Priya Nair" --team demo --db $db
```

When a later transcript labels someone differently ("Dana L."), link that label to the existing person with
`people link "Dana L." --to P1 --team demo`.

## 5. Record consent

Nothing is analysed without consent for that person and that kind of analysis (the *scope*). With real people you
would print the form, fill in its blanks and have each person sign it:

```powershell
huddlefield consent new --person "Dana Lee" --team demo --db $db > dana-consent.md
```

For the practice team, record verbal consent to group patterns and conversation roles:

```powershell
foreach ($p in "Dana Lee", "Sam Ortiz", "Priya Nair") {
  huddlefield consent verbal --person $p --team demo --scopes group,role_profile `
    --statement "Practice run with invented speakers." --template v4 --db $db
}
huddlefield consent list --team demo --db $db
```

`--template` names the form wording the person agreed to. It has no default, on purpose.

## 6. Analyse the meeting

```powershell
huddlefield analyze team-sync.vtt --team demo --date 2026-11-20 --db $db
```

The report is Markdown on standard output; redirect it to a file to keep it (`> report.md`). It shows:

- turn-taking: talk share by time and words, turns, interruptions and questions per person;
- the interruptions, with timestamps;
- a footer with the intended use and the consent each person's analysis relied on.

The session's numbers are stored in the workspace. Running the same file again replaces them.

## Next

- **Lenses** (`--lens action-modes`, `--lens interaction-field`, `--lens reply-relations`) describe conversational roles
  and how people respond to each other. They call Claude, by Anthropic, with your own API key, so **each run costs
  money**. Set the `HUDDLEFIELD_ANTHROPIC_API_KEY` user environment variable first. See the
  [coach guide](coach-guide.md#lenses).
- **Trends** appear once a person has two or more stored sessions. Try it with `samples/team-sync-week2.vtt`.
  Its new speaker, Kai Moreno, needs `people new` and consent first. `analyze` stops and lists the commands to run.
- **Questions**: `huddlefield ask "Who spoke the most?" --team demo --db $db` asks Claude about the stored meetings (**paid**, with
  the same API key). It shows what will be sent and waits for Enter. See the
  [coach guide](coach-guide.md#ask-a-question-about-your-meetings).
- **A long meeting**: `samples/team-planning-long.vtt` is a synthetic 25-minute planning meeting of the same team
  (323 utterances). Kai Moreno speaks in it too, so set Kai up as for week 2 first. It is free without `--lens`.
  With a lens it is sent in three parts: three paid calls per lens instead of one, plus one summary call with two or
  more lenses.
- **Real teams**: read the [coach guide](coach-guide.md) first. It covers your duties as the person who runs the
  analysis.
