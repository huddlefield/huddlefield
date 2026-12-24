# 0005 — Lenses are definitions run by one generic runner

**Status:** Accepted (2026-10-18)

**Context:** The architecture sketch described `ILens` as code per lens (`ComputeMetrics`,
`BuildRequest`, `Validate`), while the project rule says a lens is a folder, not a code change.
Since M2 Step 2 one generic `LensRunner` already builds every request and validates every answer
against the lens schema (ADR 0004). The lens-authoring contract gives every finding the same five
fields, so a runner needs nothing lens-specific beyond prompt, schema, model and effort. Rule 1
also needs the analysis order fixed in one place, and rule 3 needs the evidence check to hold
whichever runner is used.

**Decision:** A lens is a `LensDefinition` record in Core (id, model, effort, system prompt, output
schema, requirements), loaded from `lenses/<id>/`. One `ILensRunner`, implemented by `LensRunner` in
Huddlefield.Llm, runs every lens and returns typed `LensFinding`s or "inconclusive". Core's
`AnalysisPipeline` fixes the order (validate → consent → redact → metrics → lenses → validate
findings → re-identify), skips lenses whose requirements the session does not meet, drops findings
that cite unknown utterance IDs or pseudonyms, and restores names through `IReidentifier`, which
Privacy implements and which never reaches the Llm project.

**Alternatives considered:**
- Per-lens `ILens` classes, as first sketched: more room for unusual lenses, but each one duplicates
  the runner's request building and validation, and adding a lens becomes a code change and a review.
- Evidence check inside `LensRunner` only: works for the Claude runner, but a local-model or test
  runner could skip it; in Core it holds for all of them.

**Consequences:** Adding a lens means adding a folder; the runner, validation and re-identification
are tested once. Every lens must fit the five-field finding contract (code, participants, evidence,
rationale, confidence); a lens that needs another output shape needs a new ADR. Per-lens C# metrics
and sending metrics to the model wait until a lens needs them. Watch: `LensDefinition` needs a
consent scope when M3 adds the per-lens consent check (rule 5), and the lens loader (M2 Step 8) must
check every selected lens's schema and effort before any lens runs, so a bad lens fails before paid
calls.

**Update (2026-10-18, M2 Step 4a):** The manifest is `lens.json`, not `lens.yaml`: System.Text.Json
reads it (comments allowed), so no YAML package is needed, and `JsonSchemaValidator` checks it against
`lenses/lens.manifest.schema.json`. `LensLoader` in Huddlefield.Llm checks every lens at load time.

**Update (2026-10-25, ADR 0009):** a lens may declare report `views` from a fixed catalogue and opt into named
stuck-pattern detectors in Core; per-lens code for views and patterns is built once per kind, not per lens.

**Update (2026-10-31, ADR 0011):** a lens may declare `findings: replies` (two-person findings, checked in code) and
`chunking` for long sessions, merged all or nothing; the pipeline runs lens calls in parallel behind one cap.

**Exam link:** Agentic architecture — keep orchestration in deterministic code and make each model
call a bounded, interchangeable step behind one interface.
