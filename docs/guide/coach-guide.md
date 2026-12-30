# Coach guide

This guide is for a coach or facilitator who analyses their own team's meetings. Start with
[Get started](get-started.md) on the synthetic sample before using it with real people.

## What Huddlefield is for, and what it isn't

**Intended use:** a coach's own team-development work with the team's agreement. Huddlefield is **not** for hiring,
promotion, pay, discipline, performance rating or any decision about a person. Don't use its results for those
purposes, and don't give results to someone who would. The consent form (template v4) tells each person the same.

What it does:

- It reads a **written transcript** (WebVTT). It never uses audio, video, voice or faces.
- It counts turn-taking: talk share, turns, interruptions and questions. This is code only, with no model.
- With a **lens**, it asks Claude to code what each person *does* in the conversation (proposes, supports,
  challenges, observes; how replies build on or ignore each other). It never labels personality, character,
  feelings or mental health, and it makes no diagnoses.
- It shows trends across stored meetings and suggests things to try from a fixed playbook.

## Before the first real meeting: your duties

Huddlefield runs on your computer. Its maintainers provide software only: they receive none of your data and are
neither controller nor processor. Whoever decides to analyse the team carries the data-protection duties. That is
you, or the organisation that commissions the coaching.

- **Decide who the controller is** (you, the organisation, or both) and write it on the consent form.
- **Choose a lawful basis.** Huddlefield is built around consent per person and per scope. In an employment setting,
  consent is often not considered freely given, and the controller may need another basis, such as legitimate
  interests with a balancing test, or a works-council agreement. Consent recorded in Huddlefield is a safeguard;
  it doesn't decide your lawful basis.
- **Run a DPIA where it is required.** Systematic analysis of how employees behave is on many regulators' lists.
- **Tell people what happens**: who is responsible, the contact, the basis, how long results are kept, who receives
  data (Anthropic, possibly in the US) and their rights. Template v4 has blanks for each.
- **Use Claude under commercial terms.** Lenses, suggestions and `ask` use your API key, which is under Anthropic's
  commercial terms and data processing addendum. If you connect a Claude app through the MCP server (below), use a
  business plan (Claude Team or Enterprise) or the API, **never a personal Free, Pro or Max plan**.
- **Answer requests from the people in your team.** For access, use `people list`, `consent list`, `trend person`
  and your stored reports. For withdrawal, see [Withdrawal](#withdrawal). There is no export command yet.

These notes are not legal advice. Have your setup checked for your jurisdiction.

## The workflow

1. `workspace init <team>`: one workspace per team, in the local store (`~/.huddlefield/huddlefield.db`, or
   `--db <path>`).
2. `people new <label> --team <team> [--name <name>]`: add each person once. They get a pseudonym (P1, P2, …).
   A different label in a later transcript is linked with `people link <label> --to P3`. Two records of one person
   are merged with `people merge`. Identity is always your decision, never a model's.
3. Consent per person (next section).
4. `analyze <file.vtt> --team <team> --date <yyyy-mm-dd>`: links the speakers first and stops, listing the
   commands to run, if a label is not linked or someone lacks consent. It prints the report and stores the
   session's numbers and lens results. A re-run of the same file replaces them.
5. Over time, use `trend person <P3|name> --team <team>` and the report's "Across sessions" and "Suggestions" sections, or
   [ask a question](#ask-a-question-about-your-meetings).

## Consent

Every analysis checks, in code, each person's newest consent record against the scopes it needs. Records are
append-only: a new record replaces the old one going forward, and the history stays.

| Scope | Allows |
| --- | --- |
| `group` | Being counted in team totals (turn-taking) |
| `role_profile` | Conversation roles per person, and trends (the `action-modes` and `interaction-field` lenses) |
| `pairs` | Patterns between two people (the `reply-relations` lens) |
| `suggestions_about_me` | Suggestions that name the person |
| `transcript_retention` | Keeping their words (recorded, but nothing keeps text yet) |
| `share_totals` | Their meetings in team averages you give to others, such as management (form v4 or later; each person agrees themselves, so `consent attest` refuses it; see [Share team averages](#share-team-averages)) |

### The forms are samples

`consent new --person <p> --team <team>` prints the current form (template v4) for one person. **The templates are
sample wording, not a legally checked form.** Fill in the blanks (controller, contact, lawful basis, retention,
transfer safeguard, supervisory authority), adapt it to your setting and language, and have it checked for your
jurisdiction. Templates are never edited once used: each record names the version the person agreed to.

### Three kinds of evidence

Each command also takes `--team <team>`. `record` and `verbal` take `--person <P3|name>`; `attest` takes one
`--person` for each named person.

| Command | Evidence | Use it when |
| --- | --- | --- |
| `consent record --file <signed.pdf> --scopes … --template v4` | A signed form (Huddlefield keeps a copy and its hash) | Always, where you can |
| `consent verbal --scopes … --statement "…" --template v4` | Verbal consent, recorded by you (weaker) | You read the form's wording to the person and they agreed |
| `consent attest --scopes … --source "…" --person <p>… --members-informed --template v4` | Your attestation of an outside agreement (weakest) | A coaching agreement already covers named people |

The report footer says which kind each analysis relied on. A person's own choice always wins over an attestation.

### Withdrawal

`consent withdraw --person <p> --team <team>` takes effect at once. It deletes that person's per-session numbers,
pair rows, and every finding and pattern that names them. Some things stay:

- session totals, as anonymous team totals;
- the person and their consent records (the audit trail);
- the transcript's file name, so name files without people's names;
- reports you already printed, and copies a Claude app already received;
- numbers and codes `huddlefield ask` already sent to Anthropic, and answers you saved. Delete the saved ones yourself.

To withdraw only some scopes, record new consent with the scopes the person keeps.

## Lenses

`analyze … --lens action-modes` (repeatable) adds a lens section to the report. Each lens call sends **redacted,
pseudonymised text** to Claude. Names Huddlefield recognises (the linked people's names and aliases) become P1,
P2…, email addresses and phone numbers are removed, and the
name-to-pseudonym map never leaves your computer. The text still contains what people said. **Each lens run costs
money** on your API key. The report's usage footer shows the tokens.

| Lens | What it codes | Scope |
| --- | --- | --- |
| `action-modes` | Four conversational actions: move, follow, oppose, bystand (after Kantor, 2012; not affiliated with The Kantor Institute) | `role_profile` |
| `interaction-field` | The direction of each act on three dimensions, after Bales & Cohen (1979); not affiliated with SYMLOG Consulting Group | `role_profile` |
| `reply-relations` | How each reply relates to an earlier one: builds on, agrees, challenges, dismisses, ignores | `pairs` |

Lenses need a meeting of at least two minutes. Every finding must cite utterances from the transcript, and a finding
without valid evidence is dropped. With two or more lenses, the report adds a short cited summary.

A long meeting is sent in parts of at most 150 new utterances; each part after the first also starts with a few lines
from the one before, for context. The cost grows with the meeting's length: a lens on a one-hour meeting makes several calls, not one. The
synthetic `samples/team-planning-long.vtt` (25 minutes, 323 utterances, four speakers) goes in three parts per lens.

## Trends and suggestions

Once a person has two or more stored sessions, the report adds "Across sessions". It also adds a coach-only
"Suggestions" section, listing playbook entries whose triggers match the stored numbers. This is code only and
free. `--suggest` asks Claude to pick remedies for up to two matches (paid, only when something matches). Each later
`analyze` checks earlier suggestions against the new numbers: improved, unchanged or worse.

## Share team averages

```sh
huddlefield totals --team <team> --from 2026-10-01 --to 2026-12-15 > team-averages.md
```

This prints one page you can give to the people named on consent form v4, for example the management that commissions the
coaching. It is free and uses no model. It shows the average meeting length (pauses included), and turns, interruptions and
questions per 10 minutes; a long meeting weighs more than a short one. It has no names, codes or meeting dates.

- **A meeting counts only if** at least 5 people spoke, nobody in it has withdrawn, and each of them agreed to `group` and
  `share_totals` on form v4 or later. One refusal leaves out every meeting that person spoke in.
- **It needs at least 3 such meetings, on 3 different days.** Otherwise there is no report.
- **Analyse one version of each transcript.** An edited or re-exported file is stored as another meeting, so that meeting
  counts twice. The screen warns you when meetings share a day.
- **Pick a period that doesn't start or end on a meeting day.** The report shows the period, so it would give that date away.
- **The page shows the team's name** as you gave it to `workspace init`. Don't name a workspace after a person.
- **The notes on screen are for you only.** They list the meetings that count, the ones left out, and why, with names. The
  command above saves only the report; don't copy the notes into it.
- **Don't share reports whose periods overlap.** Comparing them can show the numbers of a single meeting. Huddlefield
  doesn't remember earlier reports, so it can't check this.
- **Meetings analysed before this version have no stored length** and are left out. Run `analyze` on the file again (free
  without `--lens`).

A report you have already shared can't be called back when someone withdraws.

## Ask a question about your meetings

```sh
huddlefield ask "How did speaking time change over the last three meetings?" --team <team>
```

Claude looks up the stored numbers and lens results it needs and answers in plain language. It never sees a transcript. Names your
computer recognizes are replaced with codes first, and you check that before anything is sent. **Each question costs money** on your API key, a few cents in our tests with the default model, and stops before it could cost more than $1.00
(calls that fail and are sent again aren't counted). `--check-only` checks the team's
store for free, but not your API key.

1. **Ask with names.** Your computer changes them to codes such as P1 and shows `Will send:` with the coded question.
2. **Read that line, then press Enter** to send it, or type `n` to cancel. These are sent as typed: a misspelled name,
   someone who isn't in the team, the team's own name, and a name in lower case that is also a word ("mark").
3. **Read the answer.** It shows names again. Add `--codes` to keep the codes, for example before pasting an answer into
   another Claude chat.
4. **Ask a follow-up**, or press Enter to finish. A follow-up is another paid question and includes the earlier questions and
   answers, in codes. If someone's consent, name or code changes in between, your computer forgets the
   earlier ones. What was already sent can't be called back.

Consent is checked on every lookup, and only consent on template v4 or later counts, because earlier forms don't describe
`ask`. It names the people not covered before anything is sent. If one person in a meeting hasn't agreed
to `group` that way, or has withdrawn, that whole meeting's numbers are withheld. Someone who agreed only to group patterns
appears as `anon-1`, a label for that meeting only. The answer can still be wrong, so check a number you want to rely on with
`trend person` or the meeting's report; `trend person` can include meetings that `ask` withholds. Form v4 says that only you see results that name
someone, so don't show an answer with names to anyone else unless the people in it agree first.

In a script, `--yes` sends one question without asking. `--model` picks another model: `haiku`, `sonnet` (the default) or
`opus`.

## Using results in a Claude app (MCP)

`huddlefield mcp --team <team>` serves one workspace, read-only, to Claude Desktop or Claude Code. It returns only
pseudonyms and numbers, and checks consent on every call. Only people whose newest consent is on template v2 or
later appear. Use a **Claude Team or Enterprise plan or the API** here, not a personal plan. The app must not be able
to read the store's folder (`~/.huddlefield/`). Setup and deny rules: [Using Huddlefield from Claude apps](../mcp-clients.md).

## Good practice

- Share what you'll do with the team before the first meeting, and the reports' purpose afterwards.
- Talk about roles and patterns, never about who someone "is".
- Keep transcripts and reports on your own computer, and delete transcripts you no longer need.
- Practise on the synthetic samples, never on a real transcript, when trying things out.

Huddlefield uses Claude, by Anthropic. It is not affiliated with or endorsed by Anthropic.
