---
name: adr
description: Record an architecture decision as a numbered ADR in docs/adr/.
disable-model-invocation: true
argument-hint: "[short decision title]"
---

Write an architecture decision record for: $ARGUMENTS

1. Find the highest number in `docs/adr/` and use the next one, zero-padded to 4 digits
   (e.g. `0004-use-sqlite-locally.md`).
2. Use this structure, and keep it under one page:
   - **Status:** Accepted (date)
   - **Context:** the forces and constraints, 3-6 sentences.
   - **Decision:** one paragraph, active voice.
   - **Alternatives considered:** each with one line on why it lost.
   - **Consequences:** what gets easier, what gets harder, what we must watch.
   - **Exam link:** which Claude Certified Architect domain this decision exercises, and the
     principle behind it (one line), or "none" with a few words on why when the decision isn't Claude-specific
     (e.g. release engineering). Don't force a fit.
3. Ask me to confirm the decision wording if anything in it is your assumption.
