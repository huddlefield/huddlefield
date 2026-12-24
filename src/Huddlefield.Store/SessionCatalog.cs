using System.Globalization;

namespace Huddlefield.Store;

/// <summary>
/// Lists a workspace's stored sessions for the MCP server (ADR 0013). Reads only ids, dates and completed lens ids.
/// </summary>
public static class SessionCatalog
{
    private const string Filter =
        "WHERE session.workspace_id = $workspace AND " + SqlCommands.HeldOnFilter;

    // LIMIT is SQLite (and PostgreSQL); Azure SQL needs OFFSET 0 ROWS FETCH NEXT n ROWS ONLY. Kept because the page
    // must be bounded in SQL: a team can store years of sessions and a model needs only the newest. Same-day meetings
    // in the order get_findings uses (latest analysed first), so the tools agree on which came first.
    private const string Page = Filter + " ORDER BY session.held_on DESC, session.analyzed_at DESC, session.id DESC LIMIT $limit";

    /// <summary>
    /// The sessions of <paramref name="workspace"/> held between <paramref name="from"/> and <paramref name="to"/>
    /// (each inclusive, either open), newest first (same day: latest analysed first, then id), at most
    /// <paramref name="limit"/>.
    /// </summary>
    public static async Task<SessionList> ListAsync(
        StoreDatabase database, Workspace workspace, DateOnly? from, DateOnly? to, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        (string, object?)[] parameters =
        [
            ("$workspace", workspace.Id.ToString("D")),
            .. SqlCommands.HeldOnParameters(from, to),
            ("$limit", limit),
        ];

        // One read transaction, so the count, the page and its lenses come from the same snapshot even while a CLI
        // command commits. BEGIN DEFERRED takes no write lock.
        using var snapshot = database.Connection.BeginTransaction(deferred: true);
        int total;
        using (var count = SqlCommands.Create(database, snapshot, "SELECT COUNT(*) FROM session " + Filter, parameters))
        {
            total = Convert.ToInt32(await count.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
        }

        var sessions = new List<(Guid Id, DateOnly HeldOn)>();
        using (var command = SqlCommands.Create(database, snapshot, "SELECT session.id, session.held_on FROM session " + Page, parameters))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                sessions.Add((Guid.Parse(reader.GetString(0)), SqlCommands.ParseDate(reader.GetString(1))));
            }
        }

        // Only the page's sessions, not every session the filter matches.
        var lenses = new Dictionary<Guid, List<string>>();
        using (var command = SqlCommands.Create(database, snapshot,
            "SELECT lens_run.session_id, lens_run.lens_id FROM lens_run "
            + "WHERE lens_run.status = 'completed' AND lens_run.session_id IN (SELECT session.id FROM session " + Page + ") "
            + "ORDER BY lens_run.session_id, lens_run.lens_id",
            parameters))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = Guid.Parse(reader.GetString(0));
                if (!lenses.TryGetValue(id, out var list))
                {
                    lenses[id] = list = [];
                }

                list.Add(reader.GetString(1));
            }
        }

        snapshot.Commit();
        return new SessionList(total, [.. sessions.Select(s => new SessionSummary(s.Id, s.HeldOn, lenses.TryGetValue(s.Id, out var l) ? l : []))]);
    }
}
