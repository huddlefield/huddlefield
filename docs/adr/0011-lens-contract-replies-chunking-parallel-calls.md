# 0011 — Reply findings, per-lens chunking and parallel lens calls

**Status:** Accepted (2026-10-31). Amends ADR 0005; extends ADR 0009.

**Context:** M4 added three lenses, and each pushed on the lens contract ADR 0005 fixed. ADR 0009 reserved
`position_plot` and `reply_matrix` as view kinds but left them unimplemented, and a reply matrix needs findings that
name two people and two utterances, which the five-field contract allows but the evidence check (rule 3) read as one
coded act. A real meeting also outgrows one call: an hour of talk is a few hundred utterances, every lens writes about
one finding per utterance, and the answer hits the output token limit long before the input window. Three lenses on one
session ran one after another, so a run cost the sum of three round trips. Trends compare sessions, so a stored result
that covers only part of a meeting would compare unlike with unlike (ADR 0006).

**Decision:** `lens.json` gains two keys, both data, both checked at load before any paid call. `findings` is `acts`
(the default) or `replies`; for `replies` the pipeline requires evidence `[reply, target, …]` where the target is an
earlier utterance by someone else, and participants exactly `[replier, target's speaker]`, dropping and counting every
finding that isn't (rule 3). `chunking` gives `max_utterances`, `max_tokens` and `overlap_utterances`; `SessionChunks`
splits a redacted session in Core, deterministically and on utterance boundaries, and each chunk after the first
carries the utterances before it as context, which the model reads but does not code. `ChunkResults.Merge` then
combines one lens's chunk answers all or nothing: any failed or inconclusive chunk makes the whole lens result failed
or inconclusive, with a reason naming the chunk by position, and the remaining chunks of that lens are never sent.
`AnalysisPipeline` runs the calls concurrently behind one `MaxParallelLensCalls` cap of 4 shared by every chunk of
every lens, each lens's first chunk first; each answer lands in its own slot, and merging, the evidence, reply and
wording checks, pattern detection and re-identification still run per lens in lens order, so the pipeline order stays
fixed in code (rule 1). M4 also implemented the two view kinds ADR 0009 had reserved; the catalogue itself is unchanged.

**Alternatives considered:**
- A separate finding record for replies: clearer types, but a second shape through the runner, the store and the
  report, where one enum and one extra check in the existing path do.
- Chunking inside `LensRunner`: hides a paid-call decision in the Llm project and leaves Core unable to check a merged
  result against the whole session.
- Merging whatever chunks completed: a usable partial report, but stored results would silently cover part of a
  meeting and trends would drift.
- Letting a failed chunk retry on its own: more completed runs, but a lens would mix answers from two attempts, and
  `LensRunner` already retries once inside the chunk (ADR 0004).
- No cap, or a cap per lens: faster still, but a long session with three lenses would open dozens of paid calls at once
  and hit rate limits.

**Consequences:** A long meeting is analysable, and a run costs roughly one lens's latency instead of three. Chunking
and the reply check are tested once in Core, over pure functions. A lens result is still all-or-nothing, so a single
bad chunk loses the lens's paid calls; the reason says which chunk, so a re-run is informed. Parallel chunks of one
lens cannot share a prompt cache, so ordering first chunks first trades some cache reuse for latency. Watch: the token
estimate is characters ÷ 4, so a chunk can overshoot on dense text; a reply finding's two participants mean every
per-person view must say whom it credits (M5 Step 0 settled this with `FindingCredit`); and the cap of 4 is a guess
about rate limits, not a measurement.

**Exam link:** Context management — split work to fit the output limit, keep every piece checkable against the whole,
and never let a partial answer pass for a complete one.
