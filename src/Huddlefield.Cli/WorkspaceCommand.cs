using Huddlefield.Store;

namespace Huddlefield.Cli;

/// <summary>
/// <c>huddlefield workspace init &lt;team&gt; [--db &lt;path&gt;]</c>: creates a team's workspace in the local store.
/// </summary>
public static class WorkspaceCommand
{
    /// <param name="team">The team name; trimmed, unique ignoring ASCII case.</param>
    /// <param name="databasePath">The store file; created with its folder if missing.</param>
    /// <param name="output">Receives the confirmation.</param>
    /// <param name="error">Receives errors.</param>
    /// <param name="cancellationToken">Cancels the database work.</param>
    public static async Task<int> InitAsync(
        string team, string databasePath, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(team);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (string.IsNullOrWhiteSpace(team))
        {
            await error.WriteLineAsync("The team name is empty: give the workspace a name, e.g. \"Alpha team\".").ConfigureAwait(false);
            return 1;
        }

        if (await StoreAccess.FullPathAsync(databasePath, error).ConfigureAwait(false) is not { } fullPath)
        {
            return 1;
        }

        try
        {
            await using var database = await StoreDatabase.OpenAsync(fullPath, cancellationToken).ConfigureAwait(false);
            var workspace = await WorkspaceStore.CreateAsync(database, team, cancellationToken).ConfigureAwait(false);
            await output.WriteLineAsync($"Created workspace '{workspace.Name}' in {fullPath}.").ConfigureAwait(false);
            return 0;
        }
        catch (WorkspaceExistsException ex)
        {
            await error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await error.WriteLineAsync("Cancelled; no workspace was created.").ConfigureAwait(false);
            return 130;
        }
        catch (Exception ex) when (StoreAccess.IsStoreError(ex))
        {
            await error.WriteLineAsync(StoreAccess.CantUse(fullPath, ex)).ConfigureAwait(false);
            return 1;
        }
    }
}
