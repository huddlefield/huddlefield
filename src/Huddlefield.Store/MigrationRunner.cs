using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Huddlefield.Store;

/// <summary>
/// Brings a database up to the newest migration. Each migration runs in its own transaction together with
/// its <c>schema_version</c> row, so a failing script leaves the database at the previous version.
/// </summary>
internal static class MigrationRunner
{
    private const string CreateVersionTable = """
        CREATE TABLE IF NOT EXISTS schema_version (
            version    INTEGER PRIMARY KEY,
            name       TEXT NOT NULL,
            applied_at TEXT NOT NULL
        )
        """;

    /// <summary>Applies every migration not yet recorded and returns the database's schema version.</summary>
    /// <exception cref="InvalidDataException">The database is newer than the migrations this build knows.</exception>
    public static async Task<int> ApplyAsync(
        SqliteConnection connection, IReadOnlyList<Migration> migrations, CancellationToken cancellationToken)
    {
        using (var create = connection.CreateCommand())
        {
            create.CommandText = CreateVersionTable;
            await create.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var known = migrations.Count == 0 ? 0 : migrations[^1].Number;
        var current = await CurrentVersionAsync(connection, transaction: null, cancellationToken).ConfigureAwait(false);
        if (current > known)
        {
            throw new InvalidDataException(
                $"The database is at schema version {current}, but this Huddlefield knows versions up to {known}: "
                + "it was created by a newer Huddlefield. Update Huddlefield to use it.");
        }

        foreach (var migration in migrations)
        {
            // Microsoft.Data.Sqlite's BeginTransaction (deferred: false, the default) issues BEGIN IMMEDIATE and
            // takes the write lock at once, so the check below sees any migration another connection applied
            // while this one waited (MigrationRunnerTests.TwoConnectionsAtOnce_ApplyEachMigrationOnce).
            using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            if (await IsAppliedAsync(connection, transaction, migration.Number, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            using (var script = connection.CreateCommand())
            {
                script.Transaction = transaction;
                script.CommandText = migration.Sql;
                await script.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            using (var record = connection.CreateCommand())
            {
                record.Transaction = transaction;
                record.CommandText = "INSERT INTO schema_version (version, name, applied_at) VALUES ($version, $name, $appliedAt)";
                record.Parameters.AddWithValue("$version", migration.Number);
                record.Parameters.AddWithValue("$name", migration.Name);
                record.Parameters.AddWithValue("$appliedAt", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                await record.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return await CurrentVersionAsync(connection, transaction: null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The schema version without creating anything: 0 when there is no <c>schema_version</c> table.</summary>
    public static async Task<int> VersionIfAnyAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        // sqlite_master is SQLite's catalogue; the hosted tier's store will use INFORMATION_SCHEMA instead.
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'schema_version'";
        var exists = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture) > 0;
        return exists ? await CurrentVersionAsync(connection, transaction: null, cancellationToken).ConfigureAwait(false) : 0;
    }

    private static async Task<int> CurrentVersionAsync(
        SqliteConnection connection, SqliteTransaction? transaction, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COALESCE(MAX(version), 0) FROM schema_version";
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
    }

    private static async Task<bool> IsAppliedAsync(
        SqliteConnection connection, SqliteTransaction transaction, int version, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM schema_version WHERE version = $version";
        command.Parameters.AddWithValue("$version", version);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture) > 0;
    }
}
