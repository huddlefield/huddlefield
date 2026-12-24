# 0004 — Structured outputs instead of forced tool_choice for lens results

**Status:** Accepted (2026-10-17)

**Context:** Rule 3 requires every lens result to be forced through a schema and validated in code.
The original design forced a single `record_findings` tool with `tool_choice`. Claude Sonnet 5.5
(the default judgment tier) and Opus 5.5 reject forced `tool_choice` (`any` or a named tool) with a
400. Structured outputs (`output_config.format`) constrain the whole response to a JSON schema and
are GA on every current model and on the Claude API, Bedrock, Vertex and Foundry. Strict tools and
structured outputs share the same schema limits: `minItems`, `maxLength`, `minimum` and similar
constraints are not enforced by the API. Lenses are bounded judgments in a fixed workflow
(ADR 0001), so the model never needs to choose between tools.

**Decision:** Each lens call requests structured output with the lens's `schema.json`. Before
sending, `LensRunner` strips the constraints the API does not support; after receiving, it
validates the full schema in code, drops findings that cite unknown utterance IDs, retries once
with the specific error, and otherwise marks the lens "inconclusive". The output mode lives only
in `LensRunner` in `Huddlefield.Llm`; lens prompts describe what each field means but never mention
tools or how the output is enforced, so lenses are unaffected if the mode changes.

**Alternatives considered:**
- Tool with `tool_choice: auto` + `strict: true`: same portability, but the model may skip the
  tool, which spends the single retry; its extra flexibility (several tools, tool loops) is what
  ADR 0001 rules out for lenses.
- Pin models that still accept forced tools (Opus 5, Sonnet 5): locks lenses to older models.

**Consequences:** One schema-valid answer per call, no tool round-trip, no per-call overhead; a new
schema has a one-time compile delay, then a 24-hour cache. Refusals (`stop_reason: "refusal"`) and
truncation (`max_tokens`) can still yield non-conforming output, so code validation stays
mandatory. Schema constraints are now split between the API and our validator; tests must cover
the code-checked ones. Switching to option B later is a `LensRunner` change only. Watch that
`IChatClient` passes `output_config.format` through (verified in the M2 Step 2 spike).

**Update (2026-10-18, M2 Step 2 spike):** The decision stands. An offline spike captured the requests
that `Anthropic` 12.58.0 builds through `IChatClient` (via a stub HTTP handler, so no API call was made):
- `ChatOptions.ResponseFormat` (JSON schema) is sent as `output_config.format`. The SDK itself moves
  constraints the API does not enforce (e.g. `maxLength`) into the field's `description`, so
  `LensRunner` sends the full schema unchanged instead of stripping it; validation in code still checks
  every constraint. The SDK omits the format entirely for an object with no properties.
- `ChatOptions.Reasoning.Effort` is sent as `output_config.effort`, with adaptive thinking.
- Cache control set on the system prompt's text content becomes `cache_control: ephemeral`.
- `stop_reason: "refusal"` comes back as `ChatFinishReason.ContentFilter`, and `max_tokens` as `Length`.
- Server-side refusal fallback (`fallbacks: "default"` with beta `server-side-fallback-2026-07-01`)
  has no `ChatOptions` field. It goes through the beta client's `RawRepresentationFactory`, inside
  `Huddlefield.Llm` only. It is Claude-API-only; Bedrock, Vertex and Foundry would need the SDK's
  client-side fallback handler instead.

No native-request escape hatch was needed beyond that factory.

**Update (2026-10-18, M2 Step 3):** Dropping findings that cite unknown utterance IDs moved from
`LensRunner` to Core's `AnalysisPipeline`, which also drops unknown pseudonyms, so rule 3 holds for any
runner (ADR 0005). `LensRunner` keeps the schema check, the retry and "inconclusive".

**Exam link:** Prompt engineering and structured output — constrain the model's output to a
schema, and still validate every result in code before trusting it.
