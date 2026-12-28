# Huddlefield.Store — data-layer rules

This project is the only one that touches the database (ADR 0006). Core and every other project work
with records and never open a connection.

## SQL
- Plain SQL, in `.sql` migration files or constant strings next to the code that runs them.
- Parameters only (`$name` with `SqliteParameter`). Never build SQL from strings or user input.
- Foreign keys on: `PRAGMA foreign_keys = ON` per connection. Explicit column lists in every
  `INSERT` and `SELECT`; no `SELECT *`.
- Stay close to standard SQL so the hosted tier's Azure SQL can reuse it later: no SQLite-only
  functions where a portable one exists, and note any you must use.

## Migrations
- `Migrations/NNNN_short_name.sql`, numbered from 0001 with no gaps, embedded in the assembly and
  applied in order on open, each in its own transaction; each applied number is recorded in
  `schema_version`, and a number already recorded is skipped.
- **Never edit, rename or delete a migration that is on `main`.** A fix is a new migration. A local
  hook blocks Claude's edits to such a file (best effort); CI blocks edits, renames and deletes.
- Create migrations with the `new-migration` skill (Claude may start it too).
- Each migration only adds or changes schema in ways existing data survives; say in its header
  comment what it changes and why.

## What never goes in the database
- Transcripts, utterance text, quotes, the API key.
- Signed consent files: only their SHA-256 and original name go in `consent`; the copy is a file named by its hash
  in `consent-files/` next to the database.
- A finding's rationale (model prose about people, which may quote them). Results are numbers, codes and utterance
  ids only; a session is identified by its transcript file's SHA-256 and file name.
- Any free text built from names or produced by a model (reasons, rationale, messages). Store codes and numbers.
- The pseudonym map only as part of a person (`person.pseudonym_number`), never as a separate export; it
  never reaches a model (rule 2, ADR 0007). Stored metrics history is for local trends and reports,
  never input to a lens, synthesis or selection call (rule 2). The MCP server's tools are the one way out to a
  model: pseudonyms only, consent checked per call (ADR 0013).

## Session completeness
- Migration 0008 backfilled `session.people` from the rows left at the upgrade, so a withdrawal before it leaves the
  head count matching while the totals still hold the withdrawn person's words and seconds.
  `SessionMetrics.Complete` checks both (count and sums); any reader that shows one session's per-person numbers
  next to its totals uses it, so a hidden share can't be derived by subtraction.
- Migration 0009 added `suggestion.pattern_lenses` and `lens_run.consent_scope` with no backfill: rows from before it
  hold NULL, and readers keep the earlier behaviour for NULL (id-order look-back; today's lens scope only). A stored
  scope only ever adds a requirement; NULL adds none, so it shows exactly what was shown before 0009.
- Migration 0012 added `session.length_seconds` with no backfill: NULL is an unknown length, and `totals` leaves the meeting
  out until `analyze` runs on its file again.
- Migration 0010 renamed the lens id `kantor` to `action-modes` in stored results (ADR 0017). A later rename of a lens
  or detector id needs a migration too: a run whose lens isn't loaded is never replaced in trends and is withheld by MCP.

## Read-only access
- The MCP server opens the store with `StoreDatabase.OpenReadOnlyAsync` (`Mode=ReadOnly`, `query_only`): it never
  creates the file, never migrates, and reports an older or newer schema instead (ADR 0013). Only CLI commands write.

## Tests
- Every test uses a temporary database file it deletes afterwards, never `~/.huddlefield`.
- The migration test applies all scripts to an empty database and checks the expected tables and
  columns exist; opens a database at the previous version and checks it upgrades; and opens a
  current database again and checks nothing is applied twice.
