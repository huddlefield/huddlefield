using Huddlefield.Core;
using Huddlefield.Llm;
using Huddlefield.Mcp;
using Huddlefield.Store;

namespace Huddlefield.Cli;

/// <summary>
/// <c>huddlefield mcp --team</c> (ADR 0013): checks the store and the workspace, then serves MCP over stdio until the
/// client closes stdin. Problems found before the server starts go to stderr with the CLI's usual hints; stdout
/// carries only the protocol. The shipped lenses are loaded at startup: their consent scopes for <c>get_findings</c>
/// and their codes for the <c>lens://</c> resources. A lens that can't be read is noted on stderr and its findings are
/// never shown (fail closed). The playbook is loaded for the <c>playbook://</c> resources; when it can't be, that is
/// noted and the server runs without them.
/// </summary>
public static class McpCommand
{
    /// <param name="lensesRoot">The shipped <c>lenses/</c> folder.</param>
    /// <param name="playbookFolder">The shipped <c>playbook/</c> folder.</param>
    public static async Task<int> RunAsync(
        string team, string databasePath, string lensesRoot, string playbookFolder, Stream input, Stream output, TextWriter error,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(team);
        ArgumentNullException.ThrowIfNull(error);
        if (await StoreAccess.FullPathAsync(databasePath, error).ConfigureAwait(false) is not { } fullPath)
        {
            return 1;
        }

        try
        {
            if (await CheckAsync(team, fullPath, error, cancellationToken).ConfigureAwait(false) is { } exitCode)
            {
                return exitCode;
            }

            var lenses = await LensesAsync(lensesRoot, error, cancellationToken).ConfigureAwait(false);
            var playbook = await PlaybookAsync(playbookFolder, lenses, error, cancellationToken).ConfigureAwait(false);

            // Store errors while serving are tool results (ToolResults.From), so only cancellation is caught here.
            await HuddlefieldServer.RunAsync(fullPath, team, lenses, playbook, ConsentFormVersion.FirstCoveringClaudeApp, input, output, cancellationToken).ConfigureAwait(false);
            return 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 130;
        }
    }

    /// <summary>
    /// Each loadable lens, through the same loader <c>analyze</c> uses. Nothing here stops the server: the metrics tools
    /// don't need lenses, and a lens left out only hides its findings and its resource.
    /// </summary>
    internal static async Task<IReadOnlyList<LensDefinition>> LensesAsync(
        string lensesRoot, TextWriter error, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<LensDefinition> lenses;
        IReadOnlyList<(string Folder, Exception Error)> skipped;
        try
        {
            (lenses, skipped) = LensLoader.LoadAll(ModelCatalog.Load(lensesRoot), lensesRoot);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            await error.WriteLineAsync($"Note: get_findings shows no findings: the lenses can't be read: {ex.Message}").ConfigureAwait(false);
            return [];
        }

        foreach (var (folder, ex) in skipped)
        {
            await error.WriteLineAsync($"Note: get_findings hides the findings of lens folder {Path.GetFileName(folder)}: {ex.Message}")
                .ConfigureAwait(false);
        }

        foreach (var lens in lenses.Where(l => LensResource.CodesSection(l.SystemPrompt) is null))
        {
            await error.WriteLineAsync(
                $"Note: there is no lens://{lens.Id} resource: its prompt.md has no codes section (the first heading after # Role).")
                .ConfigureAwait(false);
        }

        return lenses;
    }

    /// <summary>
    /// The playbook for its resources, through the loader <c>analyze</c> uses; none when it can't be read, including
    /// when an entry names a lens that didn't load (the loader's message says which).
    /// </summary>
    private static async Task<IReadOnlyList<PlaybookEntry>> PlaybookAsync(
        string playbookFolder, IReadOnlyList<LensDefinition> lenses, TextWriter error, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return PlaybookLoader.Load(playbookFolder, [.. lenses]);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            await error.WriteLineAsync($"Note: there are no playbook:// resources: the playbook can't be read: {ex.Message}").ConfigureAwait(false);
            return [];
        }
    }

    /// <summary>Checks the store and the workspace before serving (also for <c>ask</c>): null when usable, else the exit code.</summary>
    internal static async Task<int?> CheckAsync(string team, string fullPath, TextWriter error, CancellationToken cancellationToken)
    {
        // The server is usually started with --db from a client's config, so the hint names it too.
        var noWorkspace = $"No workspace '{team.Trim()}' in {fullPath}: create it with: {StoreAccess.CreateWorkspaceHint(team)} --db \"{fullPath}\"";
        try
        {
            // The server opens the store read-only on every call; this first open only checks it can.
            await using var database = await StoreDatabase.OpenReadOnlyAsync(fullPath, cancellationToken).ConfigureAwait(false);
            if (await WorkspaceStore.FindAsync(database, team, cancellationToken).ConfigureAwait(false) is null)
            {
                await error.WriteLineAsync(noWorkspace).ConfigureAwait(false);
                return 1;
            }

            return null;
        }
        catch (StoreUnavailableException ex) when (ex.Reason == StoreUnavailableReason.Missing)
        {
            await error.WriteLineAsync(noWorkspace).ConfigureAwait(false);
            return 1;
        }
        catch (StoreUnavailableException ex) when (ex.Reason == StoreUnavailableReason.OlderSchema)
        {
            await error.WriteLineAsync(
                $"The database at {fullPath} needs an upgrade the read-only server can't make: run "
                + $"huddlefield people list --team \"{team.Trim()}\" --db \"{fullPath}\" once, then start this command again.").ConfigureAwait(false);
            return 1;
        }
        catch (Exception ex) when (ex is StoreUnavailableException || StoreAccess.IsStoreError(ex))
        {
            await error.WriteLineAsync(StoreAccess.CantUse(fullPath, ex)).ConfigureAwait(false);
            return 1;
        }
    }
}
