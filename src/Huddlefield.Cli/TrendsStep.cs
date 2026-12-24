using Huddlefield.Core;
using Huddlefield.Reports;
using Huddlefield.Store;

namespace Huddlefield.Cli;

/// <summary>
/// The "Across sessions" part of <c>analyze</c> (M3 Step 7): after the session is stored, read each participant's
/// history and render their pattern lines. Only people with role_profile consent get a trend (B1), and the section
/// appears only once someone has at least two stored sessions (C1).
/// </summary>
internal static class TrendsStep
{
    /// <summary>The section, or an empty string when there is nothing across sessions yet.</summary>
    public static async Task<string> RenderAsync(
        IdentityOutcome identity, Session session, string databasePath, TextWriter error, CancellationToken cancellationToken)
    {
        if (await StoreAccess.FullPathAsync(databasePath, error).ConfigureAwait(false) is not { } fullPath)
        {
            return "";
        }

        try
        {
            await using var database = await StoreDatabase.OpenAsync(fullPath, cancellationToken).ConfigureAwait(false);
            var workspace = await WorkspaceStore.FindAsync(database, identity.Workspace, cancellationToken).ConfigureAwait(false);
            if (workspace is null)
            {
                return "";
            }

            var people = (await PersonStore.ListAsync(database, workspace, cancellationToken).ConfigureAwait(false)).ToDictionary(p => p.Id);
            var trends = new List<PersonTrend>();
            var leftOut = new List<string>();
            foreach (var participant in session.Participants)
            {
                var name = identity.PersonNames[participant.Id];
                if (!identity.Consents[participant.Id].Scopes.Contains(ConsentScope.RoleProfile))
                {
                    leftOut.Add(name);
                    continue;
                }

                // A person missing from the store (e.g. merged away meanwhile) gets no trend rather than failing the report.
                if (!identity.PersonIds.TryGetValue(participant.Id, out var personId) || !people.TryGetValue(personId, out var person))
                {
                    continue;
                }

                var history = await TrendStore.PersonHistoryAsync(database, workspace, person, cancellationToken).ConfigureAwait(false);
                trends.Add(new PersonTrend(name, history.Count, TrendRules.Evaluate(history)));
            }

            return trends.Exists(t => t.Sessions >= 2) ? MarkdownReport.RenderAcrossSessions(trends, leftOut) : "";
        }
        catch (Exception ex) when (StoreAccess.IsStoreError(ex))
        {
            await error.WriteLineAsync($"Note: couldn't read earlier sessions for the trends: {StoreAccess.CantUse(fullPath, ex)}").ConfigureAwait(false);
            return "";
        }
    }
}
