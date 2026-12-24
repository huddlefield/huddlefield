using Microsoft.Data.Sqlite;

namespace Huddlefield.Store;

/// <summary>
/// An open, migrated Huddlefield database (ADR 0006). The only place that opens a connection.
/// </summary>
public sealed class StoreDatabase : IAsyncDisposable
{
    private StoreDatabase(SqliteConnection connection, int schemaVersion)
    {
        Connection = connection;
        SchemaVersion = schemaVersion;
    }

    /// <summary>The schema version after migrations ran.</summary>
    public int SchemaVersion { get; }

    internal SqliteConnection Connection { get; }

    /// <summary>
    /// Opens the database at <paramref name="path"/> (created with its folder if missing) and applies every
    /// embedded migration it lacks.
    /// </summary>
    /// <exception cref="InvalidDataException">The database was created by a newer Huddlefield.</exception>
    public static Task<StoreDatabase> OpenAsync(string path, CancellationToken cancellationToken) =>
        OpenAsync(path, EmbeddedMigrations.Load(), cancellationToken);

    /// <summary>
    /// Opens the existing database at <paramref name="path"/> for reading only (ADR 0013): <c>Mode=ReadOnly</c> and
    /// <c>PRAGMA query_only</c>, no migrations, and nothing is created.
    /// </summary>
    /// <exception cref="StoreUnavailableException">No file, or its schema isn't this Huddlefield's.</exception>
    public static Task<StoreDatabase> OpenReadOnlyAsync(string path, CancellationToken cancellationToken) =>
        OpenReadOnlyAsync(path, LatestVersion.Value, cancellationToken);

    // The server opens the store on every tool call; the embedded scripts don't change while the process runs.
    private static readonly Lazy<int> LatestVersion = new(() => EmbeddedMigrations.Load().Count);

    internal static async Task<StoreDatabase> OpenReadOnlyAsync(string path, int expectedVersion, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            throw new StoreUnavailableException(StoreUnavailableReason.Missing);
        }

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
            // A writer holds the file only for a commit; a model shouldn't wait the default 30 s for it.
            DefaultTimeout = 5,
        }.ToString();
        var connection = new SqliteConnection(connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            using (var pragma = connection.CreateCommand())
            {
                pragma.CommandText = "PRAGMA query_only = ON; PRAGMA foreign_keys = ON";
                await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var version = await MigrationRunner.VersionIfAnyAsync(connection, cancellationToken).ConfigureAwait(false);
            if (version != expectedVersion)
            {
                throw new StoreUnavailableException(
                    version < expectedVersion ? StoreUnavailableReason.OlderSchema : StoreUnavailableReason.NewerSchema);
            }

            return new StoreDatabase(connection, version);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal static async Task<StoreDatabase> OpenAsync(
        string path, IReadOnlyList<Migration> migrations, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        if (Path.GetDirectoryName(fullPath) is { } folder)
        {
            Directory.CreateDirectory(folder);
        }

        // No pooling: one CLI run uses one connection, and closing it must release the file.
        var connectionString = new SqliteConnectionStringBuilder { DataSource = fullPath, Pooling = false }.ToString();
        var connection = new SqliteConnection(connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            using (var pragma = connection.CreateCommand())
            {
                pragma.CommandText = "PRAGMA foreign_keys = ON";
                await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var version = await MigrationRunner.ApplyAsync(connection, migrations, cancellationToken).ConfigureAwait(false);
            return new StoreDatabase(connection, version);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => Connection.DisposeAsync();
}
