using System.Globalization;
using Huddlefield.Core;
using Huddlefield.Store;

namespace Huddlefield.Cli;

/// <summary>
/// The last step of <c>analyze</c>: store the session's numbers, lens results and findings in the team's workspace
/// (M3 Step 6). Never transcript text. The same transcript file is the same session, so a re-run replaces its results.
/// </summary>
internal static class ResultsStep
{
    /// <summary>What was stored; null after writing to <paramref name="error"/> why not.</summary>
    public static async Task<SaveOutcome?> SaveAsync(
        IdentityOutcome identity, AnalysisResult result, IReadOnlyList<LensDefinition> lenses, string source, string transcriptSha256,
        DateOnly? heldOn, string databasePath, TextWriter error, CancellationToken cancellationToken)
    {
        if (await StoreAccess.FullPathAsync(databasePath, error).ConfigureAwait(false) is not { } fullPath)
        {
            return null;
        }

        try
        {
            // Pair rows only for people who both agreed to pairs (D1); the pipeline returns one result per lens, in order.
            if (lenses.Count != result.Lenses.Count)
            {
                throw new InvalidOperationException($"{lenses.Count} lenses ran but {result.Lenses.Count} results came back.");
            }

            var pairs = identity.Consents.Where(c => c.Value.Scopes.Contains(ConsentScope.Pairs)).Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
            var session = new SessionToStore(transcriptSha256, source, heldOn, result.TurnTaking!, identity.PersonIds, pairs, [.. lenses.Zip(result.Lenses)]);

            await using var database = await StoreDatabase.OpenAsync(fullPath, cancellationToken).ConfigureAwait(false);
            var workspace = await WorkspaceStore.FindAsync(database, identity.Workspace, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException($"Workspace '{identity.Workspace}' is no longer in the store.");
            var outcome = await ResultStore.SaveAsync(database, workspace, session, cancellationToken).ConfigureAwait(false);
            await error.WriteLineAsync(
                $"Stored session {outcome.HeldOn.ToString(DateOption.Format, CultureInfo.InvariantCulture)} ({source}) in workspace '{workspace.Name}'"
                + (outcome.Replaced ? ", replacing its earlier results." : ".")).ConfigureAwait(false);
            return outcome;
        }
        catch (Exception ex) when (StoreAccess.IsStoreError(ex))
        {
            await error.WriteLineAsync($"The report is complete, but storing it failed: {StoreAccess.CantUse(fullPath, ex)}").ConfigureAwait(false);
            return null;
        }
    }
}
