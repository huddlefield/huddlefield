-- 0004_answered_model: the model that actually answered a lens run (M4 Step 2). lens_run.model is the model the lens
-- asked for; a server-side refusal fallback can re-serve the call with another model, and the coach can pick the model
-- per run (analyze --model). Trends compare act mixes only within one lens version and one answering model, so the
-- answering model is stored next to the requested one.
-- answered_model: the model id the response named; NULL for runs stored before this migration, for skipped runs and
--   when the response named none or something other than a plain id (trends then use model). It is the
--   provider's model id, checked in LensRunner against a strict pattern, not model prose. Pre-0004 runs answered by
--   a fallback stay grouped under the requested model. Existing rows keep their data.

ALTER TABLE lens_run ADD COLUMN answered_model TEXT NULL;
