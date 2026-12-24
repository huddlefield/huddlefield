using System.Data.Common;

namespace Huddlefield.Cli;

/// <summary>
/// What every command that uses the local store shares: checking <c>--db</c>, recognising store errors, and the
/// "no workspace" hint.
/// </summary>
internal static class StoreAccess
{
    /// <summary>The full store path, or null after telling the user what is wrong with <paramref name="databasePath"/>.</summary>
    public static async Task<string?> FullPathAsync(string databasePath, TextWriter error)
    {
        try
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
            return Path.GetFullPath(databasePath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            await error.WriteLineAsync($"Invalid --db path '{databasePath}': give a file path such as C:\\data\\huddlefield.db.").ConfigureAwait(false);
            return null;
        }
    }

    /// <summary>Errors that mean the store file can't be used, as opposed to bugs.</summary>
    public static bool IsStoreError(Exception ex) =>
        ex is DbException or InvalidDataException or IOException or UnauthorizedAccessException;

    public static string CantUse(string fullPath, Exception ex) => $"Can't use the database at {fullPath}: {ex.Message}";

    public static string CreateWorkspaceHint(string team) => $"huddlefield workspace init \"{team.Trim()}\"";
}
