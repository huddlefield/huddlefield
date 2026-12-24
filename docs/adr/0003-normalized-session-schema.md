# 0003 — Normalized Session schema as the only input to lenses

**Status:** Accepted (2026-10-16); amended by ADR 0007 (`Pseudonym` is the stable workspace pseudonym, or null)

**Context:** Transcripts arrive in many formats (VTT now; SRT, DOCX, plain text, vendor JSON and
Teams via Graph later), each with its own quirks: speaker tags, cue ids, styling, missing timing.
Lenses must cite evidence by stable utterance IDs that code can validate (rule 3), and the privacy
step must redact one known structure before anything reaches a model (rule 2). Deterministic
metrics, lens prompts and reports all need the same view of who said what, and when. If any
component read raw formats, every new format would multiply work and risk inconsistent evidence.

**Decision:** Every ingest adapter converts its source into one immutable `Session` record defined
in `Huddlefield.Core`: participants (id, display label, pseudonym, conversation role) and utterances
(id `u0001`…, participant id, nullable start/end seconds, text, overlap flag), plus adapter
warnings. `SessionValidator` checks its invariants before analysis. Metrics, the privacy step,
lenses and reports accept only a `Session`; nothing downstream of ingest sees a raw file or format.

**Alternatives considered:**
- Lenses read raw transcripts: each lens re-parses every format, and evidence IDs differ per format.
- A format-specific model per adapter with a shared interface: same coupling, harder to validate.
- Let the model normalize the transcript: non-deterministic, costs tokens, and sends raw names to it.

**Consequences:** A new format is one adapter plus tests; nothing downstream changes. Evidence IDs
are stable and checkable, and lens results are comparable across sources. The schema becomes a
contract: adding fields (consent flag, org position in M3) needs care and, if it changes meaning,
a new ADR. Whatever an adapter drops (e.g. styling, positions) is gone for good, so adapters must
record lossy choices as warnings. Watch that `DisplayLabel`, `Source` and `Id` never reach a model.

**Exam link:** Context management — give the model one compact, consistent representation with
stable IDs, so prompts stay small and every output can be verified in code.
