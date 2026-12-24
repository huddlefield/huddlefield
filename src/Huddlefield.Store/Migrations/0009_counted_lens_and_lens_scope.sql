-- 0009_counted_lens_and_lens_scope: two values that were only known while a run was in memory (M7 Step 0; M6 close
-- C11 and the lens-scope carry-over).
-- suggestion.pattern_lenses: for a group playbook entry, the lens each pattern condition was counted from when it
--   matched (PlaybookMatch.PatternLenses), space-separated lens ids in condition order, as remedies and evidence are
--   stored. The look-back then checks a group suggestion on that lens instead of trying lenses in id order. NULL for
--   a person entry, an entry with no pattern condition, and every suggestion stored before 0009 (those keep the
--   id-order fallback; no backfill, because which lens was counted was never stored).
-- lens_run.consent_scope: the lens.json consent_scope a lens run was checked under (one of the five consent scopes),
--   so the MCP server can require that scope as well as the lens's current one (ADR 0013). NULL for runs stored
--   before 0009, which fall back to the current lens.json; no backfill, because lens ids in SQL would be wrong for any
--   local or renamed lens.
-- Existing rows keep their data.

ALTER TABLE suggestion ADD COLUMN pattern_lenses TEXT NULL CHECK (pattern_lenses IS NULL OR pattern_lenses <> '');

ALTER TABLE lens_run ADD COLUMN consent_scope TEXT NULL
    CHECK (consent_scope IS NULL OR consent_scope IN ('group', 'role_profile', 'pairs', 'suggestions_about_me', 'transcript_retention'));
