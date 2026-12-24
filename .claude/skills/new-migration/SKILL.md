---
name: new-migration
description: Add the next numbered SQL migration to Huddlefield.Store and extend the migration tests.
disable-model-invocation: true
argument-hint: "[short_name] [what it changes]"
arguments: [short_name, change]
---

Add a database migration named `$short_name` that does: $change

1. Read `src/Huddlefield.Store/CLAUDE.md` and follow it exactly.
2. Find the highest number in `src/Huddlefield.Store/Migrations/` and create the next file,
   `NNNN_$short_name.sql` (four digits, no gaps; start at 0001 if the folder is empty). Never edit,
   rename or delete an existing migration that is on `main`; if the change fixes an earlier one,
   it is still a new file.
3. Start the file with a header comment: what it changes and why. Then the SQL: explicit columns,
   foreign keys, and only schema changes that existing data survives. Ask me if the change needs data copied or
   reshaped, or if anything about the tables is unclear; do not guess column meanings.
4. Make sure the file is embedded in the assembly (the project's `Migrations/*.sql` item).
5. Extend the migration tests as `src/Huddlefield.Store/CLAUDE.md` describes: an empty database gets
   the new tables and columns; a database at the previous version upgrades; opening a current
   database again applies nothing twice.
6. Run `dotnet build -warnaserror` and `dotnet test`. Report results.
7. Propose a commit message and wait for my approval.
