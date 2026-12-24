-- 0006_detected_pattern: stuck patterns found in code per session (M5 Step 2; ADR 0009, ADR 0012). Until now they
-- were computed in the pipeline and shown only in the report; playbook triggers (Step 4) and group trends read them
-- from here. Only the detector id, the utterance ids and who spoke in it are stored, never text.
-- detected_pattern: one row per pattern a lens's detectors found in its kept findings. It belongs to its lens_run,
--   so a re-run of the lens replaces its patterns, and a kept earlier run keeps them. utterances are space-separated
--   ids in transcript order, like finding.evidence. Named detected_pattern because PATTERN is a keyword in SQL:2016
--   (MATCH_RECOGNIZE).
-- detected_pattern_participant: who spoke in it; participant_index is the order of their first act (never NULL: no
--   rows predate it). Deleting a person deletes only their row, as for finding_participant; withdrawal deletes every
--   pattern that names them (it is about them too), and merge moves the rows.
-- lens_run.patterns_complete: for a completed run whose lens declares detectors, 1 when every pattern found is
--   stored and 0 when some are missing (left out at store time by consent, or deleted by a later withdrawal); NULL for
--   runs stored before this migration and for lenses without detectors. So a trigger can tell "none found" (1, no
--   rows) from "not all stored" (0) and "never looked" (NULL). Existing rows keep their data.

ALTER TABLE lens_run ADD COLUMN patterns_complete INTEGER NULL CHECK (patterns_complete IN (0, 1));

CREATE TABLE detected_pattern (
    id         TEXT NOT NULL PRIMARY KEY,
    session_id TEXT NOT NULL,
    lens_id    TEXT NOT NULL,
    detector   TEXT NOT NULL,
    utterances TEXT NOT NULL,
    FOREIGN KEY (session_id, lens_id) REFERENCES lens_run (session_id, lens_id) ON DELETE CASCADE
);

CREATE INDEX detected_pattern_lens_run ON detected_pattern (session_id, lens_id);

CREATE TABLE detected_pattern_participant (
    pattern_id        TEXT    NOT NULL REFERENCES detected_pattern (id) ON DELETE CASCADE,
    workspace_id      TEXT    NOT NULL,
    person_id         TEXT    NOT NULL,
    participant_index INTEGER NOT NULL CHECK (participant_index >= 0),
    PRIMARY KEY (pattern_id, person_id),
    FOREIGN KEY (workspace_id, person_id) REFERENCES person (workspace_id, id) ON DELETE CASCADE
);

CREATE INDEX detected_pattern_participant_person ON detected_pattern_participant (workspace_id, person_id);
