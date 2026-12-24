using System.Globalization;
using Huddlefield.Core;
using Microsoft.Data.Sqlite;

namespace Huddlefield.Store;

/// <summary>
/// Reads stored findings and detected patterns for the MCP server (ADR 0013): ids, codes, utterance ids and pseudonym
/// numbers only. No query here selects a display name, alias, file name, hash or rationale, and none takes a name as
/// input. Only completed lens runs are read.
/// </summary>
public static class FindingCatalog
{
    // The sessions a query covers: one workspace, optionally one session, the filtered person's sessions, and dates.
    private const string Sessions =
        "SELECT session.id FROM session WHERE session.workspace_id = $workspace "
        + "AND ($session IS NULL OR session.id = $session) "
        + "AND ($person IS NULL OR session.id IN (SELECT mine.session_id FROM person_session AS mine "
        + "WHERE mine.workspace_id = $workspace AND mine.person_id = $person)) "
        + "AND " + SqlCommands.HeldOnFilter;

    private const string Findings =
        "FROM finding JOIN lens_run ON lens_run.session_id = finding.session_id AND lens_run.lens_id = finding.lens_id "
        + "WHERE lens_run.status = 'completed' AND finding.session_id IN (" + Sessions + ") "
        + "AND ($lens IS NULL OR finding.lens_id = $lens) "
        + "AND ($person IS NULL OR finding.id IN (SELECT named.finding_id FROM finding_participant AS named "
        + "WHERE named.workspace_id = $workspace AND named.person_id = $person))";

    private const string Patterns =
        "FROM detected_pattern JOIN lens_run ON lens_run.session_id = detected_pattern.session_id AND lens_run.lens_id = detected_pattern.lens_id "
        + "WHERE lens_run.status = 'completed' AND detected_pattern.session_id IN (" + Sessions + ") "
        + "AND ($lens IS NULL OR detected_pattern.lens_id = $lens) "
        + "AND ($person IS NULL OR detected_pattern.id IN (SELECT named.pattern_id FROM detected_pattern_participant AS named "
        + "WHERE named.workspace_id = $workspace AND named.person_id = $person))";

    /// <summary>
    /// The findings and patterns of <paramref name="workspace"/>'s sessions, newest first, filtered by session, person
    /// (pseudonym number: only the sessions they were in and the findings and patterns that name them), lens and dates
    /// (each inclusive, either open). Null when <paramref name="pseudonymNumber"/> names nobody in the workspace.
    /// </summary>
    /// <remarks>Not bounded in SQL: the caller must check consent per finding before it can count what it shows, and
    /// the store is local.</remarks>
    public static async Task<FindingsRead?> ReadAsync(
        StoreDatabase database, Workspace workspace, Guid? sessionId, int? pseudonymNumber, string? lensId,
        DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        var workspaceId = workspace.Id.ToString("D");

        using var snapshot = database.Connection.BeginTransaction(deferred: true);
        Guid? personId = null;
        if (pseudonymNumber is { } number)
        {
            using var command = SqlCommands.Create(database, snapshot,
                "SELECT person.id FROM person WHERE person.workspace_id = $workspace AND person.pseudonym_number = $number",
                [("$workspace", workspaceId), ("$number", number)]);
            if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not string id)
            {
                snapshot.Commit();
                return null;
            }

            personId = Guid.Parse(id);
        }

        (string, object?)[] parameters =
        [
            ("$workspace", workspaceId),
            ("$session", sessionId?.ToString("D")),
            ("$person", personId?.ToString("D")),
            ("$lens", lensId),
            .. SqlCommands.HeldOnParameters(from, to),
        ];

        var found = true;
        if (sessionId is not null)
        {
            using var command = SqlCommands.Create(database, snapshot,
                "SELECT COUNT(*) FROM session WHERE session.workspace_id = $workspace AND session.id = $session", parameters);
            found = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture) > 0;
        }

        var findingPeople = await ReadPeopleAsync(database, snapshot,
            "SELECT finding_participant.finding_id, finding_participant.person_id, person.pseudonym_number FROM finding_participant "
            + "JOIN person ON person.workspace_id = finding_participant.workspace_id AND person.id = finding_participant.person_id "
            + "WHERE finding_participant.workspace_id = $workspace AND finding_participant.finding_id IN (SELECT finding.id " + Findings + ") "
            + "ORDER BY finding_participant.finding_id, finding_participant.participant_index, finding_participant.person_id",
            parameters, cancellationToken).ConfigureAwait(false);
        var patternPeople = await ReadPeopleAsync(database, snapshot,
            "SELECT detected_pattern_participant.pattern_id, detected_pattern_participant.person_id, person.pseudonym_number FROM detected_pattern_participant "
            + "JOIN person ON person.workspace_id = detected_pattern_participant.workspace_id AND person.id = detected_pattern_participant.person_id "
            + "WHERE detected_pattern_participant.workspace_id = $workspace AND detected_pattern_participant.pattern_id IN (SELECT detected_pattern.id " + Patterns + ") "
            + "ORDER BY detected_pattern_participant.pattern_id, detected_pattern_participant.participant_index",
            parameters, cancellationToken).ConfigureAwait(false);

        var findings = new Dictionary<string, List<CatalogFinding>>(StringComparer.Ordinal);
        using (var command = SqlCommands.Create(database, snapshot,
            "SELECT finding.id, finding.session_id, finding.lens_id, finding.code, finding.confidence, finding.evidence, lens_run.consent_scope " + Findings
            + " ORDER BY finding.session_id, finding.lens_id, finding.evidence, finding.code, finding.id", parameters))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                Add(findings, reader.GetString(1), new CatalogFinding(
                    reader.GetString(2), reader.GetString(3),
                    Enum.Parse<FindingConfidence>(reader.GetString(4), ignoreCase: true),
                    reader.GetString(5).Split(' ', StringSplitOptions.RemoveEmptyEntries),
                    findingPeople.GetValueOrDefault(reader.GetString(0)) ?? [],
                    RunScope(reader, 6)));
            }
        }

        var patterns = new Dictionary<string, List<CatalogPattern>>(StringComparer.Ordinal);
        using (var command = SqlCommands.Create(database, snapshot,
            "SELECT detected_pattern.id, detected_pattern.session_id, detected_pattern.lens_id, detected_pattern.detector, detected_pattern.utterances, "
            + "lens_run.consent_scope " + Patterns
            + " ORDER BY detected_pattern.session_id, detected_pattern.lens_id, detected_pattern.utterances, detected_pattern.detector, detected_pattern.id", parameters))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                Add(patterns, reader.GetString(1), new CatalogPattern(
                    reader.GetString(2), reader.GetString(3),
                    reader.GetString(4).Split(' ', StringSplitOptions.RemoveEmptyEntries),
                    patternPeople.GetValueOrDefault(reader.GetString(0)) ?? [],
                    RunScope(reader, 5)));
            }
        }

        var sessions = new List<SessionFindings>();
        using (var command = SqlCommands.Create(database, snapshot,
            "SELECT session.id, session.held_on FROM session WHERE session.id IN (" + Sessions + ") "
            + "ORDER BY session.held_on DESC, session.analyzed_at DESC, session.id DESC", parameters))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = reader.GetString(0);
                sessions.Add(new SessionFindings(
                    Guid.Parse(id), SqlCommands.ParseDate(reader.GetString(1)),
                    findings.GetValueOrDefault(id) ?? [], patterns.GetValueOrDefault(id) ?? []));
            }
        }

        snapshot.Commit();
        return new FindingsRead(personId, found, sessions);
    }

    // NULL for a run stored before migration 0009; the column's CHECK allows only the five scope names.
    private static ConsentScope? RunScope(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null
        : ConsentNames.TryParseScope(reader.GetString(ordinal), out var scope) ? scope
        : throw new InvalidDataException($"Unknown lens run consent scope '{reader.GetString(ordinal)}' in the store.");

    private static void Add<T>(Dictionary<string, List<T>> bySession, string sessionId, T item)
    {
        if (!bySession.TryGetValue(sessionId, out var list))
        {
            bySession[sessionId] = list = [];
        }

        list.Add(item);
    }

    // Item id → the people it names, in the order the query gives.
    private static async Task<Dictionary<string, List<CatalogPerson>>> ReadPeopleAsync(
        StoreDatabase database, SqliteTransaction snapshot, string sql, (string, object?)[] parameters, CancellationToken cancellationToken)
    {
        var people = new Dictionary<string, List<CatalogPerson>>(StringComparer.Ordinal);
        using var command = SqlCommands.Create(database, snapshot, sql, parameters);
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            Add(people, reader.GetString(0), new CatalogPerson(Guid.Parse(reader.GetString(1)), reader.GetInt32(2)));
        }

        return people;
    }
}
