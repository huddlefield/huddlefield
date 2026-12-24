-- 0002_consent: consent records (M3 Step 4a; architecture.md, Consent; rule 5).
-- consent: one record per consent event for a person. Records are never updated: a change or a withdrawal is a
--   newer record, and the newest by recorded_at is the person's current consent (append-only, so the history of
--   who agreed to what, and when, is the audit trail). The composite foreign key keeps a record in its person's
--   workspace; deleting the person deletes their consent proof.
--   method: signed_form (file hash and copy), verbal (what was said; weaker evidence), withdrawal (no scopes).
--   coach_attested is allowed now so M3 Step 4b (ADR 0008) needs no table rebuild; nothing writes it before then.
--   given_on is the date the person agreed or withdrew (yyyy-mm-dd); recorded_at orders the records.
--   statement: verbal, what the person said; withdrawal, the coach's note.
-- consent_scope: the scopes one record grants, each a row, so "who has role_profile now" stays plain SQL.

CREATE TABLE consent (
    id               TEXT NOT NULL PRIMARY KEY,
    workspace_id     TEXT NOT NULL,
    person_id        TEXT NOT NULL,
    method           TEXT NOT NULL CHECK (method IN ('signed_form', 'verbal', 'withdrawal', 'coach_attested')),
    given_on         TEXT NOT NULL,
    recorded_at      TEXT NOT NULL,
    recorded_by      TEXT NOT NULL,
    template_version TEXT NULL,
    file_sha256      TEXT NULL,
    file_name        TEXT NULL,
    statement        TEXT NULL,
    CHECK (method <> 'signed_form' OR (template_version IS NOT NULL AND file_sha256 IS NOT NULL AND file_name IS NOT NULL)),
    CHECK (method <> 'verbal' OR statement IS NOT NULL),
    FOREIGN KEY (workspace_id, person_id) REFERENCES person (workspace_id, id) ON DELETE CASCADE
);

CREATE INDEX consent_person ON consent (workspace_id, person_id, recorded_at);

CREATE TABLE consent_scope (
    consent_id TEXT NOT NULL REFERENCES consent (id) ON DELETE CASCADE,
    scope      TEXT NOT NULL CHECK (scope IN ('group', 'role_profile', 'pairs', 'suggestions_about_me', 'transcript_retention')),
    PRIMARY KEY (consent_id, scope)
);
