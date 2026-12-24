using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Huddlefield.Store;

/// <summary>
/// Reads and writes the <c>workspace</c> table. Names are trimmed and compared ignoring case (the column is
/// <c>COLLATE NOCASE</c>, migration 0001).
/// </summary>
public static class WorkspaceStore
{
    // SQLITE_CONSTRAINT_UNIQUE: https://www.sqlite.org/rescode.html#constraint_unique
    private const int UniqueConstraintFailed = 2067;

    /// <summary>Creates a workspace named <paramref name="name"/>.</summary>
    /// <exception cref="ArgumentException">The name is blank.</exception>
    /// <exception cref="WorkspaceExistsException">A workspace with that name already exists.</exception>
    public static async Task<Workspace> CreateAsync(StoreDatabase database, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var workspace = new Workspace(Guid.NewGuid(), name.Trim(), DateTimeOffset.UtcNow);

        using var command = database.Connection.CreateCommand();
        command.CommandText = "INSERT INTO workspace (id, name, created_at) VALUES ($id, $name, $createdAt)";
        command.Parameters.AddWithValue("$id", workspace.Id.ToString("D"));
        command.Parameters.AddWithValue("$name", workspace.Name);
        command.Parameters.AddWithValue("$createdAt", workspace.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        try
        {
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SqliteException ex) when (ex.SqliteExtendedErrorCode == UniqueConstraintFailed)
        {
            var existing = await FindAsync(database, workspace.Name, cancellationToken).ConfigureAwait(false);
            throw new WorkspaceExistsException($"A workspace named '{existing?.Name ?? workspace.Name}' already exists.", ex);
        }

        return workspace;
    }

    /// <summary>The workspace named <paramref name="name"/>, or null.</summary>
    public static async Task<Workspace?> FindAsync(StoreDatabase database, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(name);

        using var command = database.Connection.CreateCommand();
        command.CommandText = "SELECT id, name, created_at FROM workspace WHERE name = $name";
        command.Parameters.AddWithValue("$name", name.Trim());
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new Workspace(
            Guid.Parse(reader.GetString(0)),
            reader.GetString(1),
            DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
    }
}
