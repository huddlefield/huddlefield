-- 0007_suggestion: remedy suggestions per session (M5 Step 5b; ADR 0012). Until now `analyze --suggest` only printed
-- the checked answer; Step 6 evaluates each open suggestion's success check on the next stored session, and a match
-- that already has an open suggestion is not suggested again. Only ids, versions and a status are stored: never the
-- explanation (model prose that can name or characterize people) or any other text.
-- suggestion: one row per completed, checked answer. It belongs to its session (a deleted session deletes it).
--   person_id is the person an entry is about, NULL for a group entry; entry_id and entry_version say which reviewed
--   playbook entry (and so which success check) it came from. remedies are the chosen remedy ids and evidence the cited
--   utterance ids, each space-separated like finding.evidence. selection_version, model and answered_model say which
--   selection prompt and model produced it, as for lens_run. status starts open; Step 6 sets improved, unchanged or
--   worse, and closed ends a check. A --suggest re-run of the same file replaces the row for the same entry and
--   subject (done in code).
-- suggestion_participant: everyone the suggestion names: the target person and the speakers of the cited lines.
--   Deleting a person deletes only their row here, as for finding_participant (deleting the target person deletes
--   the suggestion through person_id); withdrawal deletes every suggestion that
--   names them (it is about them too), and merge moves the rows. Its workspace_id must be its suggestion's
--   (UNIQUE (workspace_id, id) on suggestion), so a person of another workspace can never be linked.

CREATE TABLE suggestion (
    id                TEXT    NOT NULL PRIMARY KEY,
    session_id        TEXT    NOT NULL,
    workspace_id      TEXT    NOT NULL,
    person_id         TEXT    NULL,
    entry_id          TEXT    NOT NULL,
    entry_version     INTEGER NOT NULL CHECK (entry_version >= 1),
    remedies          TEXT    NOT NULL,
    evidence          TEXT    NOT NULL,
    selection_version INTEGER NOT NULL CHECK (selection_version >= 1),
    model             TEXT    NOT NULL,
    answered_model    TEXT    NULL,
    status            TEXT    NOT NULL DEFAULT 'open' CHECK (status IN ('open', 'improved', 'unchanged', 'worse', 'closed')),
    created_at        TEXT    NOT NULL,
    UNIQUE (workspace_id, id),
    FOREIGN KEY (workspace_id, session_id) REFERENCES session (workspace_id, id) ON DELETE CASCADE,
    FOREIGN KEY (workspace_id, person_id) REFERENCES person (workspace_id, id) ON DELETE CASCADE
);

CREATE INDEX suggestion_session ON suggestion (session_id);

CREATE INDEX suggestion_entry ON suggestion (workspace_id, entry_id, person_id);

CREATE TABLE suggestion_participant (
    suggestion_id TEXT NOT NULL,
    workspace_id  TEXT NOT NULL,
    person_id     TEXT NOT NULL,
    PRIMARY KEY (suggestion_id, person_id),
    FOREIGN KEY (workspace_id, suggestion_id) REFERENCES suggestion (workspace_id, id) ON DELETE CASCADE,
    FOREIGN KEY (workspace_id, person_id) REFERENCES person (workspace_id, id) ON DELETE CASCADE
);

CREATE INDEX suggestion_participant_person ON suggestion_participant (workspace_id, person_id);
