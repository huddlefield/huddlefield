-- 0001_workspace_people: the first tables (M3 Step 2; ADR 0006, ADR 0007).
-- workspace: one per coached team, the privacy boundary. Names are unique ignoring ASCII case, so
--   "alpha" and "Alpha" are one team (COLLATE NOCASE is SQLite's; Azure SQL's default collation is also
--   case-insensitive). next_pseudonym is the next free P<n>: it only grows, so a pseudonym is never reused.
-- person: one human in one workspace, with a pseudonym fixed for the life of the workspace, stored as its
--   number (3 means P3).
-- person_alias: every speaker label a person has appeared under. It carries workspace_id so the database
--   itself keeps one label pointing at one person per workspace; the composite foreign key keeps the alias
--   in its person's workspace.
-- Deleting a workspace or a person deletes its people and aliases.

CREATE TABLE workspace (
    id             TEXT    NOT NULL PRIMARY KEY,
    name           TEXT    NOT NULL COLLATE NOCASE UNIQUE,
    next_pseudonym INTEGER NOT NULL DEFAULT 1 CHECK (next_pseudonym >= 1),
    created_at     TEXT    NOT NULL
);

CREATE TABLE person (
    id               TEXT    NOT NULL PRIMARY KEY,
    workspace_id     TEXT    NOT NULL REFERENCES workspace (id) ON DELETE CASCADE,
    display_name     TEXT    NOT NULL,
    pseudonym_number INTEGER NOT NULL CHECK (pseudonym_number >= 1),
    org_position     TEXT    NULL,
    created_at       TEXT    NOT NULL,
    UNIQUE (workspace_id, pseudonym_number),
    UNIQUE (workspace_id, id)
);

CREATE TABLE person_alias (
    id           TEXT NOT NULL PRIMARY KEY,
    workspace_id TEXT NOT NULL,
    person_id    TEXT NOT NULL,
    raw_label    TEXT NOT NULL,
    source       TEXT NOT NULL CHECK (source IN ('transcript', 'coach')),
    created_at   TEXT NOT NULL,
    UNIQUE (workspace_id, raw_label),
    FOREIGN KEY (workspace_id, person_id) REFERENCES person (workspace_id, id) ON DELETE CASCADE
);

CREATE INDEX person_alias_person ON person_alias (workspace_id, person_id);
