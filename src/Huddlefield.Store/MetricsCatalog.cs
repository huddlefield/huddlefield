using Huddlefield.Core;
using Microsoft.Data.Sqlite;

namespace Huddlefield.Store;

/// <summary>
/// Reads stored turn-taking numbers for the MCP server (ADR 0013) and the team averages report (ADR 0020): ids, pseudonyms and numbers only. No query here
/// selects a display name, alias, file name or hash, and none takes a name as input.
/// </summary>
public static class MetricsCatalog
{
    private const string SessionColumns =
        "session.id, session.held_on, session.people, session.total_speaking_seconds, session.total_words, session.length_seconds";

    private const string RowColumns =
        "person_session.session_id, person_session.person_id, person.pseudonym_number, person_session.speaking_seconds, "
        + "person_session.speaking_share, person_session.words, person_session.word_share, person_session.turns, "
        + "person_session.interruptions_given, person_session.interruptions_received, person_session.questions";

    private const string RowJoin =
        "FROM person_session JOIN person ON person.workspace_id = person_session.workspace_id AND person.id = person_session.person_id ";

    /// <summary>
    /// The session's numbers, or null when <paramref name="sessionId"/> is not a session of <paramref name="workspace"/>.
    /// </summary>
    public static async Task<SessionMetrics?> ReadAsync(
        StoreDatabase database, Workspace workspace, Guid sessionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        (string, object?)[] parameters = [("$workspace", workspace.Id.ToString("D")), ("$session", sessionId.ToString("D"))];

        using var snapshot = database.Connection.BeginTransaction(deferred: true);
        var sessions = await ReadSessionsAsync(database, snapshot,
            "SELECT " + SessionColumns + " FROM session WHERE session.workspace_id = $workspace AND session.id = $session",
            RowJoin + "WHERE person_session.workspace_id = $workspace AND person_session.session_id = $session",
            parameters, cancellationToken).ConfigureAwait(false);
        snapshot.Commit();
        return sessions.Count == 0 ? null : sessions[0];
    }

    /// <summary>
    /// The person with pseudonym number <paramref name="pseudonymNumber"/> and every stored session they are in,
    /// held between <paramref name="from"/> and <paramref name="to"/> (each inclusive, either open), oldest first, each
    /// with everyone's rows (a consent check needs them all). Null when the workspace has no such person.
    /// </summary>
    /// <remarks>Not bounded in SQL: one person's meetings are few, and the caller must check consent per session
    /// before it can count what it shows.</remarks>
    public static async Task<(Guid PersonId, IReadOnlyList<SessionMetrics> Sessions)?> PersonSeriesAsync(
        StoreDatabase database, Workspace workspace, int pseudonymNumber, DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        (string, object?)[] parameters =
        [
            ("$workspace", workspace.Id.ToString("D")),
            ("$number", pseudonymNumber),
            .. SqlCommands.HeldOnParameters(from, to),
        ];

        using var snapshot = database.Connection.BeginTransaction(deferred: true);
        Guid personId;
        using (var command = SqlCommands.Create(database, snapshot,
            "SELECT person.id FROM person WHERE person.workspace_id = $workspace AND person.pseudonym_number = $number", parameters))
        {
            if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not string id)
            {
                snapshot.Commit();
                return null;
            }

            personId = Guid.Parse(id);
        }

        const string Theirs =
            "SELECT mine.session_id FROM person_session AS mine WHERE mine.workspace_id = $workspace AND mine.person_id = $person";
        const string Filter = "AND " + SqlCommands.HeldOnFilter;
        parameters = [.. parameters, ("$person", personId.ToString("D"))];
        var sessions = await ReadSessionsAsync(database, snapshot,
            "SELECT " + SessionColumns + " FROM session WHERE session.workspace_id = $workspace AND session.id IN (" + Theirs + ") "
            + Filter + " ORDER BY session.held_on, session.analyzed_at, session.id",
            RowJoin + "JOIN session ON session.workspace_id = person_session.workspace_id AND session.id = person_session.session_id "
            + "WHERE person_session.workspace_id = $workspace AND person_session.session_id IN (" + Theirs + ") " + Filter,
            parameters, cancellationToken).ConfigureAwait(false);
        snapshot.Commit();
        return (personId, sessions);
    }

    /// <summary>
    /// Every session of <paramref name="workspace"/> held from <paramref name="from"/> to <paramref name="to"/>, both
    /// included, oldest first, each with everyone's rows. The caller checks consent before it uses any of them.
    /// </summary>
    public static async Task<IReadOnlyList<SessionMetrics>> PeriodAsync(
        StoreDatabase database, Workspace workspace, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        (string, object?)[] parameters = [("$workspace", workspace.Id.ToString("D")), .. SqlCommands.HeldOnParameters(from, to)];

        using var snapshot = database.Connection.BeginTransaction(deferred: true);
        var sessions = await ReadSessionsAsync(database, snapshot,
            "SELECT " + SessionColumns + " FROM session WHERE session.workspace_id = $workspace AND " + SqlCommands.HeldOnFilter
            + " ORDER BY session.held_on, session.analyzed_at, session.id",
            RowJoin + "JOIN session ON session.workspace_id = person_session.workspace_id AND session.id = person_session.session_id "
            + "WHERE person_session.workspace_id = $workspace AND " + SqlCommands.HeldOnFilter,
            parameters, cancellationToken).ConfigureAwait(false);
        snapshot.Commit();
        return sessions;
    }

    // Sessions in the order of sessionSql, each with its rows from rowSql in pseudonym order.
    private static async Task<List<SessionMetrics>> ReadSessionsAsync(
        StoreDatabase database, SqliteTransaction snapshot, string sessionSql, string rowSql,
        (string, object?)[] parameters, CancellationToken cancellationToken)
    {
        var rows = new Dictionary<string, List<MetricsRow>>(StringComparer.Ordinal);
        using (var command = SqlCommands.Create(database, snapshot,
            "SELECT " + RowColumns + " " + rowSql + " ORDER BY person_session.session_id, person.pseudonym_number", parameters))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var session = reader.GetString(0);
                if (!rows.TryGetValue(session, out var list))
                {
                    rows[session] = list = [];
                }

                list.Add(new MetricsRow(
                    Guid.Parse(reader.GetString(1)),
                    PseudonymText.Of(reader.GetInt64(2)),
                    reader.GetDouble(3),
                    SqlCommands.NullableDouble(reader, 4),
                    reader.GetInt32(5),
                    SqlCommands.NullableDouble(reader, 6),
                    reader.GetInt32(7),
                    reader.GetInt32(8),
                    reader.GetInt32(9),
                    reader.GetInt32(10)));
            }
        }

        var sessions = new List<SessionMetrics>();
        using (var command = SqlCommands.Create(database, snapshot, sessionSql, parameters))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = reader.GetString(0);
                sessions.Add(new SessionMetrics(
                    Guid.Parse(id),
                    SqlCommands.ParseDate(reader.GetString(1)),
                    reader.IsDBNull(2) ? null : reader.GetInt32(2),
                    reader.GetDouble(3),
                    reader.GetInt32(4),
                    SqlCommands.NullableDouble(reader, 5),
                    rows.TryGetValue(id, out var found) ? found : []));
            }
        }

        return sessions;
    }
}
