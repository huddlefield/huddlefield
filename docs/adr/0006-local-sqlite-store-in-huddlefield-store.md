# 0006 — Local SQLite store in a Huddlefield.Store project

**Status:** Accepted (2026-10-20)

**Context:** M3 has to remember people, aliases, consent and per-session numbers across a team's
sessions, so trends can be computed. architecture.md already chooses SQLite for the local v1
(`~/.huddlefield/huddlefield.db`) and says trends are computed in SQL, not by Claude. Huddlefield.Core must
stay free of I/O, and no existing project owns persistence. The schema is about ten tables with
simple relations, and the project has repeatedly paid for heavy or surprising dependencies (Verify,
xunit 2, NJsonSchema), so the data layer should add as little as possible. M3 stores no transcripts.

**Decision:** We add a `Huddlefield.Store` project that references Core and owns all database I/O. It
uses Microsoft.Data.Sqlite (10.0.13, MIT; pulls Microsoft.Data.Sqlite.Core and SQLitePCLRaw 2.1.13,
Apache-2.0) with hand-written, parameterised SQL. Schema changes are numbered `.sql` migration scripts
embedded in the assembly and applied in order on open, recorded in a `schema_version` table; scripts
are never edited after they ship. The database defaults to `~/.huddlefield/huddlefield.db` and the
caller (the CLI) can pass another path, which tests use for a temporary file. Core keeps its records
and gains no store interface until a second implementation (the hosted tier's Azure SQL) exists.

**Alternatives considered:**
- EF Core with migrations: generated migrations and LINQ, but a large dependency that hides the SQL
  the trends are written in.
- Dapper over Microsoft.Data.Sqlite: less mapping code, but a third-party package for about ten
  tables of simple reads and writes.
- JSON files per session: no dependency, but trends across sessions would be hand-written loops
  instead of SQL, and integrity (foreign keys, merges) would be ours to enforce.
- Persistence in Core: breaks the rule that Core has no I/O.

**Consequences:** Every query is visible SQL that tests can run against a real SQLite file, and
trends stay plain `GROUP BY` queries. We write the row mapping and the migration runner ourselves, and
a bad migration script cannot be fixed in place, only followed by a new one. The native SQLite
library ships per platform with the tool; CI covers Windows and Linux. Watch: keep the SQL close to
standard so the hosted tier's Azure SQL can share it later; only one process writes to the file at a
time, which fits a single coach's machine but not a server.

**Exam link:** Context management — keep long-lived state as small, queryable numbers so later model
calls and reports never need old transcripts.
