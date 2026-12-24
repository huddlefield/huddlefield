using Microsoft.Data.Sqlite;

namespace Huddlefield.Store;

/// <summary>Store errors other projects need to tell apart without depending on SQLite types.</summary>
public static class StoreErrors
{
    // https://www.sqlite.org/rescode.html#busy and #locked. SqliteException.IsTransient doesn't report these.
    private const int Busy = 5;
    private const int Locked = 6;

    /// <summary>True when another connection holds the store and the same call may succeed in a moment.</summary>
    public static bool IsBusy(Exception exception) =>
        exception is SqliteException { SqliteErrorCode: Busy or Locked };
}
