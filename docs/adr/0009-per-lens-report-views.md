# 0009 — Per-lens report views declared in lens.json

**Status:** Accepted (2026-10-25). Amends ADR 0005.

**Context:** Every lens is rendered the same way: a code table per person and a list of findings. Kantor's value lies
partly in sequences (stuck patterns such as courteous compliance), SYMLOG needs a position per person, and reply
relations need a who-replies-to-whom matrix. ADR 0005 keeps lenses as data and deferred per-lens code "until a lens
needs it"; Kantor now does. Trends need results that are deterministic and comparable across sessions, and rule 1
gives the model only bounded, checkable judgments.

**Decision:** `lens.json` may list `views`, each one kind from a fixed catalogue implemented and tested once in
Huddlefield.Reports (`code_table`, `finding_list`, `sequence_patterns`; `position_plot` and `reply_matrix` when their
lenses arrive), with small validated parameters. An unknown kind or parameter fails at load, before any paid call. A
lens without `views` gets `code_table` and `finding_list`, today's layout. Numbers a view needs are computed in Core
by pure functions over the validated findings and their utterance order. Stuck patterns are named detectors in Core
(for example `kantor.courteous_compliance`), which a lens opts into with `patterns` in lens.json; a detector reports
the pattern with its evidence utterance ids, and its result is what trends use. The model never detects a pattern:
the synthesis call (M4 Step 8), which reads only validated lens outputs, receives the detected patterns and may
describe how each played out, in schema-checked text tied to the detector's evidence.

**Alternatives considered:**
- A view class per lens (with a shared base class): no repetition, but every lens becomes code and the report must
  know every lens id, against ADR 0005.
- Templates in the lens folder: needs a template engine, and can't compute sequences.
- A rule language for patterns in lens.json: new patterns without code, but a homemade language that tends to grow.
- The model naming patterns: more nuance, but it costs tokens, varies between runs and weakens trends.
- The model proposing patterns from a fixed list, verified in code against their evidence: catches what fixed rules
  miss, but adds a second source of patterns to reconcile; kept as a later option if detectors prove too narrow
  (coach flags on findings would show it).

**Consequences:** Lenses stay folders, and each view kind and detector is tested once. Detected patterns are
deterministic, so they can be stored and trended like codes, while the synthesis adds nuance in wording only. A new
kind of view, or a new pattern, is a code change and a review; the model can't surface a pattern the detectors don't
know. Watch: keep the catalogue small, since a view kind earns its place only when a real lens needs it; and keep the
synthesis to describing detected patterns, never adding new ones.

**Exam link:** Agentic architecture — compute in code what can be computed, and give the model only the judgment
code can't make: here, explaining a pattern code has already found.
