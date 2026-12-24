# 0007 — Stable workspace pseudonyms and code-plus-coach identity resolution

**Status:** Accepted (2026-10-20)

**Context:** Trends need the same human linked across sessions, but transcripts only carry speaker
labels, which vary ("Sarah Chen", "S. Chen", "Speaker 2"). Rule 6 forbids asking the model who is
who. M2's redactor numbers pseudonyms per session in speaking order, so P1 can be a different person
each time, while architecture.md wants a person's pseudonym fixed for the life of the workspace.
`Participant.Pseudonym` (ADR 0003) has been unused since `RedactedParticipant` arrived, and the
pseudonym map has so far lived only in memory.

**Decision:** Each person gets a pseudonym when the coach creates them: the next free `P<n>` in their
workspace, never reused, even after a person is deleted; a merge keeps the older pseudonym. Before
analysis, code resolves every speaker label against the workspace's people: an exact alias match
links automatically; a close match (same name after normalising case, accents and "Last, First"
order, or a matching initial plus surname) is only proposed, never linked automatically; anything
else is unresolved. If any label is unresolved, `analyze` stops with exit code 1 and lists each
label with its suggestions; the coach answers with `huddlefield people link <label> --to <person>` or
`--new`, which saves the label as an alias. Resolved participants carry their workspace pseudonym in
`Participant.Pseudonym`, and the redactor uses it as given; it numbers by speaking order only when no
participant has one (no workspace), and treats a mix as an invalid session. This amends ADR 0003:
`Pseudonym` is the stable workspace pseudonym, or null.

**Alternatives considered:**
- Per-session pseudonyms with a stored session-to-person map: P1 would mean different people in
  different sessions, which makes stored findings and later synthesis confusing.
- Ask the model to match labels: forbidden by rule 6, and it would send names to the model.
- Fuzzy matching with an auto-link threshold: convenient, but one wrong merge corrupts a person's
  history silently.
- Interactive prompts during `analyze`: harder to test and to script; can be added later.

**Consequences:** Findings and metrics are comparable across sessions under one pseudonym, and the
coach decides every uncertain link. The first session of a new team needs a few `people` commands
before it runs. The pseudonym map is now persisted, in the local store on the coach's machine: it
still never reaches a model, but "the map never leaves this process" becomes "the map never leaves
the coach's machine", and CLAUDE.md must say so. Watch: a stable pseudonym is a persistent
identifier, so stored pseudonymized data is still personal data; deletion must remove it.

**Exam link:** Agentic architecture — keep identity, a decision with lasting consequences, in
deterministic code plus a human confirmation, and give the model only stable opaque ids.

**Update (2026-10-25, as built in M3):** the commands are `huddlefield people link "<label>" --to <P3|name> --team <t>`
and `huddlefield people new "<label>" --team <t> [--name <name>]`. Since M3 Step 5, `analyze` also stops without a
workspace, because consent can't be checked otherwise; the speaking-order fallback remains in the redactor for
callers that pass no pseudonyms. A merge combines aliases, consent and stored results, and is refused while either
person's newest consent is a withdrawal or when both appear in one stored session.
