# 0012 — Playbook entries as reviewed data, triggers matched in code, remedies picked by the model

**Status:** Accepted (2026-10-31). Builds on ADR 0004 (structured output), ADR 0005 (lenses as data), ADR 0009
(patterns found in code) and ADR 0010 (bounded, cited model calls).

**Context:** M5 turns stored patterns and trends into one or two suggestions per session. Suggestions are advice about
real people, so a remedy the model invents can't be reviewed, cited or checked later; architecture.md asks for remedies
from a curated playbook only. Rule 1 allows the model only bounded, schema-checked judgments, and the same data must
always flag the same entries, or trends of "what was tried" mean nothing. The store keeps no model prose (ADR 0010),
and `suggestions_about_me` is already a consent scope with no reader. Lenses and the synthesis already load JSON with a
schema, checked at startup; YAML, which architecture.md names, would need a new package for no new capability.

**Decision:** Playbook entries are data in `playbook/<entry-id>.json`, checked against `playbook/entry.schema.json` at
load, before any paid call, and reviewed like a lens. Each entry has an id, a version, a name and its framework source,
a `trigger` written only in terms code already computes (stored metrics, lens code shares, detected patterns, with
thresholds and a minimum session count), remedies with stable ids and an audience, and a `success_check` naming one
metric, a direction and a target. Code matches every entry's trigger against the stored data, deterministically. For
each match, one call, configured like the synthesis in `playbook/selection/` (prompt, schema, model tier, version),
gets the entry and the bounded, pseudonymized evidence that triggered it, and picks one or two of the entry's remedy ids
with a short explanation and cited utterance ids, under a JSON schema with one retry, then "inconclusive". Code drops
any answer whose remedy ids aren't in the entry, whose evidence ids weren't in the input, or whose text fails the rule 4
wording check. The store keeps the entry id and version, the chosen remedy ids, the evidence ids, the target person if
any, and the check's status (open, improved, unchanged, worse, closed), never the explanation. An entry that names one
person runs only if that person's newest consent grants `suggestions_about_me`; a group entry needs `group` from
everyone it counts. Suggestions appear only in the coach's report; nothing goes to participants in v1.

**Alternatives considered:**
- Model-written suggestions: the most tailored, but nothing reviewed, citable or checkable, and closest to coaching
  advice nobody approved.
- Code picks the remedy too: fully deterministic, but needs a rule per team context that the playbook can't foresee.
- Triggers judged by the model: flexible, but the same data could flag different entries on two runs.
- YAML entries, as architecture.md says: easier to hand-edit, but a new package and a second loader beside JSON.
- Store the explanation: a fuller history, but model prose can name or characterize people, and ADR 0010 keeps none.
- A participant view now: useful, but it needs a consent model for who sees what (v2 in architecture.md).

**Consequences:** Every suggestion traces to a reviewed entry and to utterances, and its check can be evaluated next
session. Adding an entry is a data change, but a trigger can only use what code already computes, so a new kind of
trigger is a code change. Each match is one paid call, so the cap of one or two suggestions per session also caps cost.
Old reports can't reproduce the explanation; the report reruns nothing and shows only the stored ids and check results.
architecture.md must change from `playbook/*.yaml` to JSON. Watch: that entries stay descriptions of behaviour and
actions, never of personality (rule 4); that a success check compares like with like when a lens version changes; and
who authors and cites the first entries (an open question in architecture.md).

**Amended (2026-11-01, M5 Step 3):** a trigger has exactly one subject, `person` (metrics, lens code shares) or
`group` (detected patterns), which is the entry's scope; and the `success_check` measures that subject: a metric or a
lens code for a person entry, a pattern count for a group entry, rather than always a metric. architecture.md has the
details.

**Amended (2026-11-03, M5 Step 4):** a person entry also needs the person's current `role_profile`, since its trigger
reads their history across sessions, which is a personal trend; a group entry counts a stored pattern only if everyone
in it currently grants `group`, and leaving one out makes that session's count partial (a lower bound). A match also
needs the session just analysed among the matched sessions, with its lens evidence only from lenses that completed in
this run (a re-run without a lens keeps its stored results), so a run without the lens never re-matches an old streak
and pays for a suggestion with no evidence from today's meeting.

**Amended (2026-11-05, M5 Step 5a):** the selection call runs only with `analyze --suggest`, so a run never pays for it
unasked and a run without lenses stays free and key-free. The cap is two calls per run, in matcher order (entry id,
then person); a match with nothing to cite doesn't use a place, and later matches are named as not suggested. The input
is the count of matched sessions and this meeting's values (no earlier numbers: rule 2) plus bounded, redacted lines of
the meeting just analysed (architecture.md lists the bounds); others' lines go out only when a lens completed this run,
so everyone granted its scope (rule 5); findings' rationale is never sent. The call's schema lists the remedy and line
ids, so a wrong id is retried. Code also drops an answer that picks a remedy twice or names a pseudonym that is neither
in the meeting nor in a cited line.

**Amended (2026-11-05, M5 Step 5b):** a kept answer is stored as ids only (migration 0007: `suggestion` and
`suggestion_participant`), never the explanation. A suggestion names its target person and the speakers of the lines it
cites; a withdrawal by any of them deletes it, and a merge moves it (refused when both people are in one suggestion). A
group suggestion can outlive the withdrawal of a pattern member whose lines it didn't cite, since it holds no id of
theirs. A match whose entry already has an open suggestion for the same subject from another meeting, any entry version,
is not suggested again. A `--suggest` re-run of the same file replaces that meeting's open suggestion for the same entry
and subject only when the new answer is kept, as a lens run is kept over a failed re-run; a checked one is never
replaced. The save re-checks consent in its transaction (withdrawal of anyone named; the target's
`suggestions_about_me` and `role_profile`), so a change made during the run wins.

**Amended (2026-11-06, M5 Step 6):** every `analyze` with a workspace checks the stored suggestions that are not closed,
in code and before matching, so a checked suggestion no longer blocks a new one. The check session is the first stored
session after the suggestion's own where the check can be evaluated like for like with it (the same lens version and
model; a pattern's full count). Improved means the target is met; worse means strictly further the wrong way than the
suggestion's own session; anything else is unchanged. A suggestion closes without a result when its entry is gone or at
another version, or the lens has moved to another version or model before any check. Consent is the matcher's: a person
check needs the target's `suggestions_about_me` and `role_profile`, and a pattern counts only with everyone's `group`.
A pattern baseline may be a lower bound (as the matcher allows); worse is then decided only where the bound proves it.
Checks that are not closed are evaluated again on every run and only a changed status is stored (no migration: 0007's
status list already has every value), so a re-run or a deleted check session is reflected. Closed is final; a re-run of
that meeting with `--suggest` may store a new suggestion in its place.

**Amended (2026-11-06, M5 Step 7):** matches, suggestions and checks move from stderr into the report's coach-only
Suggestions section, above the consent footer, so the playbook steps now run before the report is written (with
`--suggest`, the report waits for the calls). The section shows this run's suggestions (remedies, explanation, cited lines
as timestamps, the success check), the checks of earlier suggestions for this meeting's people and the team, and the
matches without a suggestion with their reason. A person's check is shown only under the matcher's consent rule and is
otherwise only counted. The explanation is still never stored, so it appears only in the report of the run that made it.
Nothing goes to participants; a participant view stays a v2 option gated on per-person consent.

**Amended (2026-11-09, M5 close):** a match needs the current session to be the newest of its streak, so a meeting
analysed after a later one never matches (its suggestion would be checked by a meeting held before the remedy could be
tried). A group entry's call cites only patterns whose people all grant `group`, as the matcher counts them. Its
coach-only explanation may describe a cited speaker who hasn't granted `suggestions_about_me`: their `group` and lens
consent cover what is sent, and nothing about them is stored beyond the participant row, which their withdrawal deletes.
A check closes without a result only when the entry's lens, as loaded now, is at another version or model than the
baseline run asked for (not the one that answered, which a refusal fallback can change); a one-off `--model` run
leaves it open, and a coach who always runs another model than the lens's default gets a close where no later session
has the value. No call is made for a meeting whose suggestion has already been
checked, and a suggestion the store refuses because consent changed during the run is not shown either; the save now
also refuses when anyone it names no longer grants `group`. A broken lens
folder is skipped with a note instead of disabling matching.

**Amended (2026-11-10, M6 Step 0):** `speaking_share_vs_even` divides by the session's stored head count
(`session.people`, migration 0008: the transcript's speakers when it was analysed), not by the people still stored, so
a later withdrawal no longer shifts past values or flips a stored check. Sessions stored before 0008 keep the count
they had at the upgrade. A group entry's call cites patterns only from the lens the matcher counted each condition
from in the meeting just analysed, which the match records (`PlaybookMatch.PatternLenses`); none recorded, none cited.
A transcript with no speakers stores no head count (NULL). A match also needs no later stored meeting that the
look-back would judge its suggestion by, even one the trigger can't be evaluated in (the matcher asks `SuggestionCheck`).

**Amended (2026-11-17, M7 Step 0b):** a group suggestion stores the lens the matcher counted each pattern condition
from (`suggestion.pattern_lenses`, migration 0009, in trigger order), and the look-back checks the success check's
pattern on that lens only. If that lens isn't loaded any more, nothing is decided and the suggestion stays open,
rather than being judged by another lens's detector, as for any lens that isn't loaded (M5 close); while it is open,
the entry isn't suggested to that team again. A loaded lens at another version closes it as before. A row from before 0009 (NULL), or a stored list that no longer
fits the trigger, falls back to the earlier rule: each lens that looked for the pattern, in id order. Person entries
store NULL.

**Exam link:** Prompt engineering — constrain the model to choose among reviewed options and explain, so code can hold
every answer to the data it was given.
