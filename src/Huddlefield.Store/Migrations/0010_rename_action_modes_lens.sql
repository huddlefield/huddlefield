-- 0010_rename_action_modes_lens: stored results follow the lens rename kantor -> action-modes (M8 Step 6a; ADR 0017).
-- Without it the old runs stay as their own trend series that no new run replaces, and the MCP server withholds their
-- findings and counts them as not consented, because no loaded lens has the old id.
-- lens_run, finding, detected_pattern: the lens id, and the four detector ids, take their new names. finding and
--   detected_pattern reference lens_run by (session_id, lens_id), so each run is copied under the new id, its rows
--   are moved to the copy, and the old run is deleted. The rows keep their ids, so their participants stay linked.
-- suggestion.pattern_lenses: the counted lens takes its new name. The spaces are doubled first because REPLACE doesn't
--   see overlapping matches ('kantor kantor').
-- Lens versions stay as stored (2 or lower), so trends don't mix old codes with version 3's.
-- A session with a run under both names (only an unreleased build or a local lens can have stored both) keeps the
--   action-modes one, unless only the kantor run completed: a completed run is never dropped for one without results.
-- suggestion.entry_id is left alone: the renamed entries are also at a new version, so the next analyze closes their
--   suggestions either way, open or already checked.
-- No other rows change.

DELETE FROM lens_run
WHERE lens_id = 'action-modes'
  AND status <> 'completed'
  AND EXISTS (SELECT 1 FROM lens_run AS old WHERE old.session_id = lens_run.session_id AND old.lens_id = 'kantor' AND old.status = 'completed');

DELETE FROM lens_run
WHERE lens_id = 'kantor'
  AND EXISTS (SELECT 1 FROM lens_run AS renamed WHERE renamed.session_id = lens_run.session_id AND renamed.lens_id = 'action-modes');

INSERT INTO lens_run (session_id, lens_id, lens_version, model, status, attempts, dropped_findings, dropped_for_wording,
    input_tokens, cache_read_tokens, cache_write_tokens, output_tokens, ran_at, answered_model, patterns_complete, consent_scope)
SELECT session_id, 'action-modes', lens_version, model, status, attempts, dropped_findings, dropped_for_wording,
    input_tokens, cache_read_tokens, cache_write_tokens, output_tokens, ran_at, answered_model, patterns_complete, consent_scope
FROM lens_run
WHERE lens_id = 'kantor';

UPDATE finding SET lens_id = 'action-modes' WHERE lens_id = 'kantor';

UPDATE detected_pattern SET lens_id = 'action-modes' WHERE lens_id = 'kantor';

UPDATE detected_pattern SET detector = CASE detector
        WHEN 'kantor.courteous_compliance' THEN 'action-modes.untested_agreement'
        WHEN 'kantor.point_counterpoint' THEN 'action-modes.proposal_objection_loop'
        WHEN 'kantor.serial_ignoring' THEN 'action-modes.unanswered_proposals'
        ELSE 'action-modes.passed_over_observation'
    END
WHERE detector IN ('kantor.courteous_compliance', 'kantor.point_counterpoint', 'kantor.serial_ignoring', 'kantor.disabled_bystander');

DELETE FROM lens_run WHERE lens_id = 'kantor';

UPDATE suggestion
SET pattern_lenses = TRIM(REPLACE(REPLACE(' ' || REPLACE(pattern_lenses, ' ', '  ') || ' ', ' kantor ', ' action-modes '), '  ', ' '))
WHERE ' ' || pattern_lenses || ' ' LIKE '% kantor %';
