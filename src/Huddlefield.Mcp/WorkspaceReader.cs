using Huddlefield.Store;

namespace Huddlefield.Mcp;

/// <summary>
/// The one workspace a server process serves (ADR 0013). Each call opens the store read-only and looks the team up
/// again, so it sees what the CLI stored since and holds no lock between calls.
/// </summary>
/// <param name="firstForm">The first consent form that describes this server's client.</param>
internal sealed class WorkspaceReader(string databasePath, string team, int firstForm)
{
    public int FirstForm => firstForm;

    public async Task<T> ReadAsync<T>(Func<StoreDatabase, Workspace, Task<T>> read, CancellationToken cancellationToken)
    {
        await using var database = await StoreDatabase.OpenReadOnlyAsync(databasePath, cancellationToken).ConfigureAwait(false);
        var workspace = await WorkspaceStore.FindAsync(database, team, cancellationToken).ConfigureAwait(false)
            ?? throw new ToolFailure(new ToolError(ToolCategory.Unavailable, false, ToolResults.WorkspaceGoneMessage));
        return await read(database, workspace).ConfigureAwait(false);
    }
}
