using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Huddlefield.Store;

/// <summary>
/// Building blocks the table classes share: parameterised commands, write transactions and timestamps.
/// </summary>
internal static class SqlCommands
{
    // SQLITE_CONSTRAINT_UNIQUE: https://www.sqlite.org/rescode.html#constraint_unique
    public const int UniqueConstraintFailed = 2067;

    /// <summary>How dates (not timestamps) are stored: ISO 8601, so text order is date order.</summary>
    public const string DateFormat = "yyyy-MM-dd";

    /// <summary>A command with <paramref name="parameters"/> bound by name; SQL is never built from values.</summary>
    public static SqliteCommand Create(
        StoreDatabase database, SqliteTransaction? transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        var command = database.Connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    /// <summary>Runs a statement inside <paramref name="transaction"/>; returns the number of rows it changed.</summary>
    public static async Task<int> ExecuteAsync(
        StoreDatabase database, SqliteTransaction transaction, string sql, (string Name, object? Value)[] parameters, CancellationToken cancellationToken)
    {
        using var command = Create(database, transaction, sql, parameters);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    // BEGIN IMMEDIATE (Microsoft.Data.Sqlite's default): the write lock is taken before anything is read, so a second
    // process waits instead of reading stale values (PersonStoreTests.ConcurrentCreates_GetDistinctPseudonyms).
    public static async Task<SqliteTransaction> BeginAsync(StoreDatabase database, CancellationToken cancellationToken) =>
        (SqliteTransaction)await database.Connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

    public static string Timestamp(DateTimeOffset value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    public static DateTimeOffset ParseTimestamp(string text) =>
        DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    /// <summary>
    /// The one date filter for the MCP catalogs: <c>session.held_on</c> between <c>$from</c> and <c>$to</c>, each
    /// inclusive and open when null. Bind both with <see cref="HeldOnParameters"/>.
    /// </summary>
    public const string HeldOnFilter = "($from IS NULL OR session.held_on >= $from) AND ($to IS NULL OR session.held_on <= $to)";

    /// <summary>The <c>$from</c> and <c>$to</c> parameters of <see cref="HeldOnFilter"/>.</summary>
    public static (string Name, object? Value)[] HeldOnParameters(DateOnly? from, DateOnly? to) =>
    [
        ("$from", from is { } f ? Date(f) : null),
        ("$to", to is { } t ? Date(t) : null),
    ];

    public static string Date(DateOnly value) => value.ToString(DateFormat, CultureInfo.InvariantCulture);

    public static DateOnly ParseDate(string text) => DateOnly.ParseExact(text, DateFormat, CultureInfo.InvariantCulture);

    public static string? NullableString(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    public static double? NullableDouble(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetDouble(ordinal);
}
