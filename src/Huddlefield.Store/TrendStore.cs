using System.Globalization;
using Huddlefield.Core;

namespace Huddlefield.Store;

/// <summary>
/// Reads a person's stored history for trends (M3 Step 7): plain SQL over <c>session</c>, <c>person_session</c>,
/// <c>lens_run</c> and <c>finding</c>, never transcripts and never a model. <see cref="TrendRules"/> turns it into
/// pattern lines.
/// </summary>
public static class TrendStore
{
    /// <summary>Every stored session the person was in, oldest first (by meeting date, then when it was analysed).</summary>
    public static async Task<IReadOnlyList<PersonSessionHistory>> PersonHistoryAsync(
        StoreDatabase database, Workspace workspace, Person person, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(person);
        (string, object?)[] ids = [("$workspace", workspace.Id.ToString("D")), ("$person", person.Id.ToString("D"))];

        // Completed lens runs in the person's sessions, with how many findings of each code name them alone: a finding
        // about two people (a reply) is not either person's act, and replies are gathered under pairs consent, not
        // role_profile. A run holding such findings (a replies lens) is left out as a whole, so it never reads as "none".
        // The model is the one that answered, or the requested one for runs stored before migration 0004.
        var runs = new Dictionary<string, Dictionary<(string Lens, int Version, string Model), Dictionary<string, int>>>(StringComparer.Ordinal);
        var requested = new Dictionary<(string Session, string Lens), string>();
        using (var command = SqlCommands.Create(database, null,
            "SELECT lens_run.session_id, lens_run.lens_id, lens_run.lens_version, COALESCE(lens_run.answered_model, lens_run.model), lens_run.model FROM lens_run "
            + "JOIN person_session ON person_session.session_id = lens_run.session_id "
            + "WHERE person_session.workspace_id = $workspace AND person_session.person_id = $person AND lens_run.status = 'completed' "
            + "AND NOT EXISTS (SELECT finding.id FROM finding JOIN finding_participant ON finding_participant.finding_id = finding.id "
            + "WHERE finding.session_id = lens_run.session_id AND finding.lens_id = lens_run.lens_id "
            + "GROUP BY finding.id HAVING COUNT(*) > 1)",
            ids))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var session = reader.GetString(0);
                if (!runs.TryGetValue(session, out var lenses))
                {
                    runs[session] = lenses = [];
                }

                lenses[(reader.GetString(1), reader.GetInt32(2), reader.GetString(3))] = new Dictionary<string, int>(StringComparer.Ordinal);
                requested[(session, reader.GetString(1))] = reader.GetString(4);
            }
        }

        using (var command = SqlCommands.Create(database, null,
            "SELECT finding.session_id, lens_run.lens_id, lens_run.lens_version, COALESCE(lens_run.answered_model, lens_run.model), finding.code, COUNT(*) FROM finding "
            + "JOIN lens_run ON lens_run.session_id = finding.session_id AND lens_run.lens_id = finding.lens_id "
            + "JOIN finding_participant ON finding_participant.finding_id = finding.id "
            + "WHERE finding_participant.workspace_id = $workspace AND finding_participant.person_id = $person AND lens_run.status = 'completed' "
            + "AND (SELECT COUNT(*) FROM finding_participant AS other WHERE other.finding_id = finding.id) = 1 "
            + "GROUP BY finding.session_id, lens_run.lens_id, lens_run.lens_version, COALESCE(lens_run.answered_model, lens_run.model), finding.code",
            ids))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                runs[reader.GetString(0)][(reader.GetString(1), reader.GetInt32(2), reader.GetString(3))][reader.GetString(4)] = reader.GetInt32(5);
            }
        }

        // session.people is the head count stored with the session (0008), never a count of the rows left after a
        // withdrawal. It is NULL only for a session with no speakers or (backfill) nobody left, which has no
        // person_session row to join. The IS NOT NULL is a guard: a session without a head count has no even share,
        // and reading the NULL would throw after a run's paid lens calls instead of leaving that one session out.
        var history = new List<PersonSessionHistory>();
        using (var command = SqlCommands.Create(database, null,
            "SELECT session.id, session.held_on, session.source, session.people, "
            + "person_session.speaking_share, person_session.turns, person_session.interruptions_given, "
            + "person_session.interruptions_received, person_session.questions "
            + "FROM person_session JOIN session ON session.id = person_session.session_id "
            + "WHERE person_session.workspace_id = $workspace AND person_session.person_id = $person AND session.people IS NOT NULL "
            + "ORDER BY session.held_on, session.analyzed_at, session.id",
            ids))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var session = reader.GetString(0);
                IReadOnlyList<LensCodeCounts> lenses = runs.TryGetValue(session, out var found)
                    ? [.. found.OrderBy(l => l.Key.Lens, StringComparer.Ordinal).Select(l => new LensCodeCounts(l.Key.Lens, l.Key.Version, l.Value, l.Key.Model, requested.GetValueOrDefault((session, l.Key.Lens))))]
                    : [];
                history.Add(new PersonSessionHistory(
                    Guid.Parse(session),
                    SqlCommands.ParseDate(reader.GetString(1)),
                    reader.GetString(2),
                    reader.GetInt32(3),
                    SqlCommands.NullableDouble(reader, 4),
                    reader.GetInt32(5),
                    reader.GetInt32(6),
                    reader.GetInt32(7),
                    reader.GetInt32(8),
                    lenses));
            }
        }

        return history;
    }

    /// <summary>
    /// Every stored session of the team, oldest first (as <see cref="PersonHistoryAsync"/> orders them), with each
    /// completed lens run's stored patterns and who is in them, for group triggers (M5 Step 4). No utterance ids.
    /// </summary>
    public static async Task<IReadOnlyList<GroupSessionHistory>> GroupHistoryAsync(
        StoreDatabase database, Workspace workspace, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        (string, object?)[] ids = [("$workspace", workspace.Id.ToString("D"))];

        var people = new Dictionary<string, List<Guid>>(StringComparer.Ordinal);
        using (var command = SqlCommands.Create(database, null,
            "SELECT detected_pattern_participant.pattern_id, detected_pattern_participant.person_id FROM detected_pattern_participant "
            + "JOIN detected_pattern ON detected_pattern.id = detected_pattern_participant.pattern_id "
            + "JOIN lens_run ON lens_run.session_id = detected_pattern.session_id AND lens_run.lens_id = detected_pattern.lens_id "
            + "WHERE detected_pattern_participant.workspace_id = $workspace AND lens_run.status = 'completed' "
            + "ORDER BY detected_pattern_participant.pattern_id, detected_pattern_participant.participant_index",
            ids))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var pattern = reader.GetString(0);
                if (!people.TryGetValue(pattern, out var list))
                {
                    people[pattern] = list = [];
                }

                list.Add(Guid.Parse(reader.GetString(1)));
            }
        }

        var patterns = new Dictionary<(string Session, string Lens), List<PatternPeople>>();
        using (var command = SqlCommands.Create(database, null,
            "SELECT detected_pattern.id, detected_pattern.session_id, detected_pattern.lens_id, detected_pattern.detector FROM detected_pattern "
            + "JOIN session ON session.id = detected_pattern.session_id "
            + "JOIN lens_run ON lens_run.session_id = detected_pattern.session_id AND lens_run.lens_id = detected_pattern.lens_id "
            + "WHERE session.workspace_id = $workspace AND lens_run.status = 'completed' "
            + "ORDER BY detected_pattern.utterances, detected_pattern.detector, detected_pattern.id",
            ids))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var key = (reader.GetString(1), reader.GetString(2));
                if (!patterns.TryGetValue(key, out var list))
                {
                    patterns[key] = list = [];
                }

                list.Add(new PatternPeople(reader.GetString(3), people.TryGetValue(reader.GetString(0), out var who) ? who : []));
            }
        }

        var runs = new Dictionary<string, List<LensPatternRun>>(StringComparer.Ordinal);
        using (var command = SqlCommands.Create(database, null,
            "SELECT lens_run.session_id, lens_run.lens_id, lens_run.lens_version, COALESCE(lens_run.answered_model, lens_run.model), "
            + "lens_run.patterns_complete, lens_run.model FROM lens_run JOIN session ON session.id = lens_run.session_id "
            + "WHERE session.workspace_id = $workspace AND lens_run.status = 'completed' ORDER BY lens_run.session_id, lens_run.lens_id",
            ids))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var (session, lens) = (reader.GetString(0), reader.GetString(1));
                if (!runs.TryGetValue(session, out var list))
                {
                    runs[session] = list = [];
                }

                list.Add(new LensPatternRun(
                    lens,
                    reader.GetInt32(2),
                    reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetInt32(4) == 1,
                    patterns.TryGetValue((session, lens), out var found) ? found : [],
                    reader.GetString(5)));
            }
        }

        var history = new List<GroupSessionHistory>();
        using (var command = SqlCommands.Create(database, null,
            "SELECT id, held_on FROM session WHERE workspace_id = $workspace ORDER BY held_on, analyzed_at, id",
            ids))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var session = reader.GetString(0);
                history.Add(new GroupSessionHistory(
                    Guid.Parse(session),
                    SqlCommands.ParseDate(reader.GetString(1)),
                    runs.TryGetValue(session, out var found) ? found : []));
            }
        }

        return history;
    }
}
