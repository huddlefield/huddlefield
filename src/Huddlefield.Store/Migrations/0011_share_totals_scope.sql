-- 0011_share_totals_scope: a sixth consent scope, share_totals (M8 Step 6c, ADR 0020): the person's meetings may be
-- included in team averages the coach gives to others, such as management. Consent form v4 is the first to ask for it.
-- SQLite can't change a CHECK, so consent_scope is rebuilt with the same columns, keys and rows; nothing references it.
-- Nobody gets the new scope here: only a new consent record can grant it.
-- lens_run.consent_scope keeps its five values: no lens runs under share_totals.

CREATE TABLE consent_scope_new (
    consent_id TEXT NOT NULL REFERENCES consent (id) ON DELETE CASCADE,
    scope      TEXT NOT NULL CHECK (scope IN ('group', 'role_profile', 'pairs', 'suggestions_about_me', 'transcript_retention', 'share_totals')),
    PRIMARY KEY (consent_id, scope)
);

INSERT INTO consent_scope_new (consent_id, scope)
SELECT consent_id, scope FROM consent_scope;

DROP TABLE consent_scope;

ALTER TABLE consent_scope_new RENAME TO consent_scope;
