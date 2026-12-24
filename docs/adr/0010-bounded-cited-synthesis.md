# 0010 — Synthesis: one bounded, cited summary call over validated lens results

**Status:** Accepted (2026-10-27). Builds on ADR 0004 (structured output), ADR 0005 (lenses as data) and ADR 0009
(patterns found in code).

**Context:** With three lenses, a coach reads three sections that never refer to each other; architecture.md plans one
synthesis call that reads only the validated lens outputs, never the transcript. A long meeting now gives 1,000+
findings per lens (M4 Step 7), so sending every finding would be unbounded. Rule 1 allows only bounded, schema-checked
judgments; rule 3 asks that every claim cite valid evidence; ADR 0009 says the model describes detected patterns and
never adds new ones. The store keeps no model prose, so a summary can't be stored, and suggestions belong to the M5
playbook, not here.

**Decision:** After the lenses are checked and before names are restored, the pipeline makes one synthesis call when
two or more lenses completed. Code builds a bounded, pseudonymized input: turn-taking numbers, each lens's code counts
per person and in total, interaction-field positions as net shares, the reply matrix, how many patterns each detector
found with the first 10 of them, and a sample of findings with rationales (the first acts of the first 3 patterns per
detector, plus up to 3 per lens, person and code); every number the model may quote is given, never left to compute. The model answers with 1–5
observations under a JSON schema (fewer when little was found, never padded); each holds text of at most 300 characters, cited utterance ids, the people involved
and, where it describes one, a detected pattern. An answer that breaks the schema gets one retry with the errors, then
"inconclusive". Code then keeps only observations whose every cited id was in the input, whose pattern was detected,
whose people are session pseudonyms and whose text passes the rule 4 wording check; the rest are dropped and counted,
as for lens findings. The prompt, schema, model tier, effort and version live in a `synthesis/` folder, loaded like a
lens but not one. The summary is shown at the top of the report, labelled as model-written, and is not stored. No new
consent scope: only lenses that passed consent feed it.

**Alternatives considered:**
- One narrative paragraph: reads well, but code can't tie each claim to its evidence.
- A summary per person: concrete, but closest to profiling a person (rule 4).
- Every validated finding as input: most complete, but unbounded on long meetings.
- A lens folder with a special flag: reuses the loader, but bends the lens contract (consent scope, findings, views).
- The prompt as an embedded resource: simplest, but prompt changes become code changes, with no version to show.
- Only with an `--summary` option: explicit cost, but one more thing to remember for one small call.

**Consequences:** Coaches get a cross-lens view whose every point can be traced to utterances, and the input stays
small however long the meeting. Each run with two or more lenses makes one extra paid call. Names are restored later
in the pipeline, after the synthesis. A new kind of folder needs its own loader and tests. Watch: that observations stay
descriptions of what was found, never advice or a judgment of a person, and that the sample doesn't hide what the
counts show (the counts are always sent in full).

**Exam link:** Context management — summarize from validated outputs, not raw transcripts, and give the model a
bounded input it can be held to.
