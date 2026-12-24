-- 0003_results: analysed sessions and their numbers (M3 Step 6; architecture.md, data model). No transcript text,
-- utterance text or quotes are stored: only the transcript's SHA-256, its file name, numbers, codes and utterance ids.
-- session: one row per analysed meeting, keyed by the transcript file's hash within a workspace, so re-running the
--   same file updates the same row (idempotent); held_on changes only when a date is given again. Totals stay as
--   anonymous team totals when a person withdraws.
-- person_session: one row per person per session (turn-taking numbers). It also stands in for architecture.md's
--   session_participant, since conversation roles are not recorded yet.
-- pair_session: interruptions per ordered pair (A->B differs from B->A); written only when both people consented to
--   pairs.
-- lens_run: one row per lens per session, with the lens version, requested model and token usage, so trends stay
--   comparable after a prompt change. A re-run replaces only the lenses it ran. The reason for a skipped or
--   inconclusive run is not stored: it can name people or carry model text; the report shows it instead.
-- finding / finding_participant: each finding's code, confidence and evidence utterance ids, and who it is about.
--   The rationale text is not stored.
-- Composite foreign keys keep every row in one workspace. Deleting a workspace, session or lens run deletes what
-- belongs to it; deleting a person deletes their numbers, pair rows and finding links.

CREATE TABLE session (
    id                     TEXT    NOT NULL PRIMARY KEY,
    workspace_id           TEXT    NOT NULL REFERENCES workspace (id) ON DELETE CASCADE,
    transcript_sha256      TEXT    NOT NULL,
    source                 TEXT    NOT NULL,
    held_on                TEXT    NOT NULL,
    analyzed_at            TEXT    NOT NULL,
    total_speaking_seconds REAL    NOT NULL,
    total_words            INTEGER NOT NULL,
    UNIQUE (workspace_id, transcript_sha256),
    UNIQUE (workspace_id, id)
);

CREATE TABLE person_session (
    session_id             TEXT    NOT NULL,
    workspace_id           TEXT    NOT NULL,
    person_id              TEXT    NOT NULL,
    speaking_seconds       REAL    NOT NULL,
    speaking_share         REAL    NULL,
    words                  INTEGER NOT NULL,
    word_share             REAL    NULL,
    turns                  INTEGER NOT NULL,
    interruptions_given    INTEGER NOT NULL,
    interruptions_received INTEGER NOT NULL,
    questions              INTEGER NOT NULL,
    PRIMARY KEY (session_id, person_id),
    FOREIGN KEY (workspace_id, session_id) REFERENCES session (workspace_id, id) ON DELETE CASCADE,
    FOREIGN KEY (workspace_id, person_id) REFERENCES person (workspace_id, id) ON DELETE CASCADE
);

CREATE INDEX person_session_person ON person_session (workspace_id, person_id);

CREATE TABLE pair_session (
    session_id     TEXT    NOT NULL,
    workspace_id   TEXT    NOT NULL,
    from_person_id TEXT    NOT NULL,
    to_person_id   TEXT    NOT NULL,
    interruptions  INTEGER NOT NULL CHECK (interruptions > 0),
    PRIMARY KEY (session_id, from_person_id, to_person_id),
    CHECK (from_person_id <> to_person_id),
    FOREIGN KEY (workspace_id, session_id) REFERENCES session (workspace_id, id) ON DELETE CASCADE,
    FOREIGN KEY (workspace_id, from_person_id) REFERENCES person (workspace_id, id) ON DELETE CASCADE,
    FOREIGN KEY (workspace_id, to_person_id) REFERENCES person (workspace_id, id) ON DELETE CASCADE
);

CREATE TABLE lens_run (
    session_id          TEXT    NOT NULL REFERENCES session (id) ON DELETE CASCADE,
    lens_id             TEXT    NOT NULL,
    lens_version        INTEGER NOT NULL CHECK (lens_version >= 1),
    model               TEXT    NOT NULL,
    status              TEXT    NOT NULL CHECK (status IN ('completed', 'inconclusive', 'skipped')),
    attempts            INTEGER NOT NULL,
    dropped_findings    INTEGER NOT NULL,
    dropped_for_wording INTEGER NOT NULL,
    input_tokens        INTEGER NULL,
    cache_read_tokens   INTEGER NULL,
    cache_write_tokens  INTEGER NULL,
    output_tokens       INTEGER NULL,
    ran_at              TEXT    NOT NULL,
    PRIMARY KEY (session_id, lens_id)
);

CREATE TABLE finding (
    id         TEXT NOT NULL PRIMARY KEY,
    session_id TEXT NOT NULL,
    lens_id    TEXT NOT NULL,
    code       TEXT NOT NULL,
    confidence TEXT NOT NULL CHECK (confidence IN ('low', 'medium', 'high')),
    evidence   TEXT NOT NULL,
    FOREIGN KEY (session_id, lens_id) REFERENCES lens_run (session_id, lens_id) ON DELETE CASCADE
);

CREATE INDEX finding_lens_run ON finding (session_id, lens_id);

CREATE TABLE finding_participant (
    finding_id   TEXT NOT NULL REFERENCES finding (id) ON DELETE CASCADE,
    workspace_id TEXT NOT NULL,
    person_id    TEXT NOT NULL,
    PRIMARY KEY (finding_id, person_id),
    FOREIGN KEY (workspace_id, person_id) REFERENCES person (workspace_id, id) ON DELETE CASCADE
);

CREATE INDEX finding_participant_person ON finding_participant (workspace_id, person_id);
