using System.Globalization;
using Huddlefield.Core;
using Microsoft.Data.Sqlite;

namespace Huddlefield.Store;

/// <summary>
/// Reads and writes analysed sessions (migration 0003): numbers, codes and ids, never transcript text. A session is
/// keyed by its transcript's SHA-256, so saving the same file again replaces its numbers (idempotent); lens results are
/// replaced only for the lenses run this time.
/// </summary>
public static class ResultStore
{
    /// <summary>Stores <paramref name="session"/> in one transaction.</summary>
    /// <exception cref="ArgumentException">A participant, or a finding's participant, has no person.</exception>
    public static async Task<SaveOutcome> SaveAsync(
        StoreDatabase database, Workspace workspace, SessionToStore session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(session);
        var workspaceId = workspace.Id.ToString("D");
        var now = SqlCommands.Timestamp(DateTimeOffset.UtcNow);

        using var transaction = await SqlCommands.BeginAsync(database, cancellationToken).ConfigureAwait(false);
        string? existing;
        using (var find = SqlCommands.Create(database, transaction,
            "SELECT id FROM session WHERE workspace_id = $workspace AND transcript_sha256 = $sha",
            ("$workspace", workspaceId), ("$sha", session.TranscriptSha256)))
        {
            existing = await find.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
        }

        var sessionId = existing ?? Guid.NewGuid().ToString("D");
        var heldOn = (session.HeldOn ?? (existing is null ? DateOnly.FromDateTime(DateTime.Now) : null)) is { } day ? SqlCommands.Date(day) : null;
        var totals = new (string, object?)[]
        {
            ("$id", sessionId), ("$workspace", workspaceId), ("$sha", session.TranscriptSha256), ("$source", session.Source),
            ("$heldOn", heldOn), ("$analyzedAt", now),
            ("$seconds", session.TurnTaking.TotalSpeakingSeconds), ("$words", session.TurnTaking.TotalWords),
            // NULL for a transcript with no speakers: no even share to divide by, and nobody to read it.
            ("$people", session.TurnTaking.Participants.Count is > 0 and var count ? count : null),
            ("$length", session.TurnTaking.LengthSeconds),
        };
        await SqlCommands.ExecuteAsync(database, transaction, existing is null
            ? "INSERT INTO session (id, workspace_id, transcript_sha256, source, held_on, analyzed_at, total_speaking_seconds, total_words, people, length_seconds) "
              + "VALUES ($id, $workspace, $sha, $source, $heldOn, $analyzedAt, $seconds, $words, $people, $length)"
            : "UPDATE session SET source = $source, held_on = COALESCE($heldOn, held_on), analyzed_at = $analyzedAt, total_speaking_seconds = $seconds, "
              + "total_words = $words, people = $people, length_seconds = $length WHERE id = $id AND workspace_id = $workspace AND transcript_sha256 = $sha",
            totals, cancellationToken).ConfigureAwait(false);

        // Consent was read when the run started; someone who withdrew since then is not stored (their withdrawal
        // already deleted their history, and must not be undone by a run that was in flight). People with no consent
        // record at all never get here: analyze stops before the pipeline for them (rule 5). A lens run keeps the
        // counts it reported; findings dropped here are not added to its dropped counts.
        var withdrawn = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (participantId, personId) in session.PersonIds)
        {
            if (await ConsentStore.NewestMethodAsync(database, transaction, workspaceId, personId.ToString("D"), cancellationToken)
                .ConfigureAwait(false) == ConsentMethod.Withdrawal)
            {
                withdrawn.Add(participantId);
            }
        }

        // Turn-taking is recomputed on every run, so its rows are replaced as a whole.
        await SqlCommands.ExecuteAsync(database, transaction, "DELETE FROM person_session WHERE session_id = $id", [("$id", sessionId)], cancellationToken).ConfigureAwait(false);
        await SqlCommands.ExecuteAsync(database, transaction, "DELETE FROM pair_session WHERE session_id = $id", [("$id", sessionId)], cancellationToken).ConfigureAwait(false);
        foreach (var person in session.TurnTaking.Participants.Where(p => !withdrawn.Contains(p.ParticipantId)))
        {
            await SqlCommands.ExecuteAsync(database, transaction,
                "INSERT INTO person_session (session_id, workspace_id, person_id, speaking_seconds, speaking_share, words, word_share, turns, interruptions_given, interruptions_received, questions) "
                + "VALUES ($session, $workspace, $person, $seconds, $share, $words, $wordShare, $turns, $given, $received, $questions)",
                [("$session", sessionId), ("$workspace", workspaceId), ("$person", PersonId(session, person.ParticipantId)),
                 ("$seconds", person.SpeakingSeconds), ("$share", person.SpeakingShare), ("$words", person.Words),
                 ("$wordShare", person.WordShare), ("$turns", person.Turns), ("$given", person.InterruptionsGiven),
                 ("$received", person.InterruptionsReceived), ("$questions", person.Questions)],
                cancellationToken).ConfigureAwait(false);
        }

        var pairs = session.TurnTaking.Interruptions
            .Where(i => session.PairsConsented.Contains(i.InterrupterId) && session.PairsConsented.Contains(i.InterruptedId))
            .Where(i => !withdrawn.Contains(i.InterrupterId) && !withdrawn.Contains(i.InterruptedId))
            .GroupBy(i => (i.InterrupterId, i.InterruptedId));
        foreach (var pair in pairs)
        {
            await SqlCommands.ExecuteAsync(database, transaction,
                "INSERT INTO pair_session (session_id, workspace_id, from_person_id, to_person_id, interruptions) VALUES ($session, $workspace, $from, $to, $count)",
                [("$session", sessionId), ("$workspace", workspaceId), ("$from", PersonId(session, pair.Key.InterrupterId)),
                 ("$to", PersonId(session, pair.Key.InterruptedId)), ("$count", pair.Count())],
                cancellationToken).ConfigureAwait(false);
        }

        // A failed or inconclusive lens has no usable answer: an earlier completed run of it stays as it was (a temporary
        // outage or one cut-off chunk must not wipe good results). Without one, a failed lens stores nothing and an
        // inconclusive one is stored as inconclusive. A lens skipped for consent always replaces its earlier run.
        var kept = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (lens, result) in session.Lenses)
        {
            if (result.Status is LensStatus.Failed or LensStatus.Inconclusive)
            {
                using var earlier = SqlCommands.Create(database, transaction,
                    "SELECT COUNT(*) FROM lens_run WHERE session_id = $session AND lens_id = $lens AND status = 'completed'",
                    ("$session", sessionId), ("$lens", lens.Id));
                if (Convert.ToInt64(await earlier.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture) > 0)
                {
                    kept.Add(lens.Id);
                    continue;
                }

                if (result.Status == LensStatus.Failed)
                {
                    continue;
                }
            }

            await SaveLensAsync(database, transaction, workspaceId, sessionId, session, lens, result, withdrawn, now, cancellationToken).ConfigureAwait(false);
        }

        string storedOn;
        using (var date = SqlCommands.Create(database, transaction, "SELECT held_on FROM session WHERE id = $id", ("$id", sessionId)))
        {
            storedOn = (string)(await date.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new SaveOutcome(
            Guid.Parse(sessionId), existing is not null, SqlCommands.ParseDate(storedOn), kept);
    }

    /// <summary>The stored session with this transcript hash, or null.</summary>
    internal static async Task<Guid?> FindSessionAsync(
        StoreDatabase database, Workspace workspace, string transcriptSha256, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        using var find = SqlCommands.Create(database, null,
            "SELECT id FROM session WHERE workspace_id = $workspace AND transcript_sha256 = $sha",
            ("$workspace", workspace.Id.ToString("D")), ("$sha", transcriptSha256));
        return await find.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is string id ? Guid.Parse(id) : null;
    }

    /// <summary>The stored session, or null if it isn't in this workspace.</summary>
    internal static async Task<StoredSession?> ReadSessionAsync(
        StoreDatabase database, Workspace workspace, Guid sessionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        var ids = new (string, object?)[] { ("$session", sessionId.ToString("D")), ("$workspace", workspace.Id.ToString("D")) };

        string sha, source, heldOn;
        double seconds;
        int words;
        using (var command = SqlCommands.Create(database, null,
            "SELECT transcript_sha256, source, held_on, total_speaking_seconds, total_words FROM session WHERE id = $session AND workspace_id = $workspace",
            ids))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            (sha, source, heldOn, seconds, words) = (reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetDouble(3), reader.GetInt32(4));
        }

        var people = new List<ParticipantTurnTaking>();
        using (var command = SqlCommands.Create(database, null,
            "SELECT person_id, speaking_seconds, speaking_share, words, word_share, turns, interruptions_given, interruptions_received, questions "
            + "FROM person_session WHERE session_id = $session AND workspace_id = $workspace ORDER BY person_id", ids))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                people.Add(new ParticipantTurnTaking(
                    reader.GetString(0), reader.GetDouble(1), SqlCommands.NullableDouble(reader, 2), reader.GetInt32(3), SqlCommands.NullableDouble(reader, 4),
                    reader.GetInt32(5), reader.GetInt32(6), reader.GetInt32(7), reader.GetInt32(8)));
            }
        }

        var pairs = new List<StoredPair>();
        using (var command = SqlCommands.Create(database, null,
            "SELECT from_person_id, to_person_id, interruptions FROM pair_session WHERE session_id = $session AND workspace_id = $workspace "
            + "ORDER BY from_person_id, to_person_id", ids))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                pairs.Add(new StoredPair(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)), reader.GetInt32(2)));
            }
        }

        var findings = await ReadFindingsAsync(database, ids, cancellationToken).ConfigureAwait(false);
        var patterns = await ReadPatternsAsync(database, ids, cancellationToken).ConfigureAwait(false);
        var runs = new List<StoredLensRun>();
        using (var command = SqlCommands.Create(database, null,
            "SELECT lens_id, lens_version, model, status, attempts, dropped_findings, dropped_for_wording, input_tokens, cache_read_tokens, "
            + "cache_write_tokens, output_tokens, answered_model, patterns_complete FROM lens_run WHERE session_id = $session ORDER BY lens_id", ids))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var lensId = reader.GetString(0);
                var usage = reader.IsDBNull(7)
                    ? null
                    : new LensUsage(reader.GetInt64(7), reader.GetInt64(8), reader.GetInt64(9), reader.GetInt64(10));
                runs.Add(new StoredLensRun(
                    lensId, reader.GetInt32(1), reader.GetString(2), Enum.Parse<LensStatus>(reader.GetString(3), ignoreCase: true),
                    reader.GetInt32(4), reader.GetInt32(5), reader.GetInt32(6), usage,
                    findings.TryGetValue(lensId, out var list) ? list : [], SqlCommands.NullableString(reader, 11),
                    patterns.TryGetValue(lensId, out var found) ? found : [], reader.IsDBNull(12) ? null : reader.GetInt64(12) == 1));
            }
        }

        return new StoredSession(
            sessionId, sha, source, SqlCommands.ParseDate(heldOn), seconds, words, people, pairs, runs);
    }

    /// <summary>
    /// How often each person replied to another with each code in one stored session, for a lens whose findings are
    /// replies: the replier is the finding's participant at index 0, the target the one at index 1. Findings stored
    /// before migration 0005 have no index and are not counted. Only pairs where both people's current consent includes
    /// pairs are returned (a newer record may have dropped the scope without a withdrawal).
    /// </summary>
    /// <exception cref="ArgumentException">The lens's findings are acts, whose participant order means nothing.</exception>
    internal static async Task<IReadOnlyList<StoredReplyCount>> ReplyCountsAsync(
        StoreDatabase database, Workspace workspace, Guid sessionId, LensDefinition lens, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(lens);
        if (lens.Shape != FindingShape.Replies)
        {
            throw new ArgumentException($"Lens {lens.Id}'s findings are not replies.", nameof(lens));
        }

        var consents = await ConsentStore.CurrentAsync(database, workspace, cancellationToken).ConfigureAwait(false);
        bool Pairs(Guid person) => consents.TryGetValue(person, out var record) && record.Scopes.Contains(ConsentScope.Pairs);
        var counts = new List<StoredReplyCount>();
        using var command = SqlCommands.Create(database, null,
            "SELECT replier.person_id, target.person_id, finding.code, COUNT(*) FROM finding "
            + "JOIN finding_participant replier ON replier.finding_id = finding.id AND replier.participant_index = 0 "
            + "JOIN finding_participant target ON target.finding_id = finding.id AND target.participant_index = 1 "
            + "WHERE finding.session_id = $session AND finding.lens_id = $lens AND replier.workspace_id = $workspace "
            + "GROUP BY replier.person_id, target.person_id, finding.code ORDER BY replier.person_id, target.person_id, finding.code",
            ("$session", sessionId.ToString("D")), ("$lens", lens.Id), ("$workspace", workspace.Id.ToString("D")));
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            counts.Add(new StoredReplyCount(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)), reader.GetString(2), reader.GetInt32(3)));
        }

        return [.. counts.Where(c => Pairs(c.From) && Pairs(c.To))];
    }

    /// <summary>
    /// Deletes everything stored about one person (withdrawal, architecture.md): their per-session numbers, pair rows
    /// involving them and every finding, detected pattern or suggestion that names them, even one that also names someone
    /// else (it is about them too). Session totals, lens runs and their dropped counts stay: they hold no one's identity.
    /// </summary>
    internal static async Task<HistoryDeleted> DeletePersonHistoryAsync(
        StoreDatabase database, SqliteTransaction transaction, string workspaceId, string personId, CancellationToken cancellationToken)
    {
        (string, object?)[] person = [("$workspace", workspaceId), ("$person", personId)];
        var findings = await SqlCommands.ExecuteAsync(database, transaction,
            "DELETE FROM finding WHERE id IN (SELECT finding_id FROM finding_participant WHERE workspace_id = $workspace AND person_id = $person)",
            person, cancellationToken).ConfigureAwait(false);
        // The runs those patterns belong to no longer hold everything their detectors found.
        await SqlCommands.ExecuteAsync(database, transaction,
            "UPDATE lens_run SET patterns_complete = 0 WHERE EXISTS (SELECT 1 FROM detected_pattern "
            + "JOIN detected_pattern_participant ON detected_pattern_participant.pattern_id = detected_pattern.id "
            + "WHERE detected_pattern.session_id = lens_run.session_id AND detected_pattern.lens_id = lens_run.lens_id "
            + "AND detected_pattern_participant.workspace_id = $workspace AND detected_pattern_participant.person_id = $person)",
            person, cancellationToken).ConfigureAwait(false);
        var patterns = await SqlCommands.ExecuteAsync(database, transaction,
            "DELETE FROM detected_pattern WHERE id IN "
            + "(SELECT pattern_id FROM detected_pattern_participant WHERE workspace_id = $workspace AND person_id = $person)",
            person, cancellationToken).ConfigureAwait(false);
        var suggestions = await SqlCommands.ExecuteAsync(database, transaction,
            "DELETE FROM suggestion WHERE id IN (SELECT suggestion_id FROM suggestion_participant WHERE workspace_id = $workspace AND person_id = $person)",
            person, cancellationToken).ConfigureAwait(false);
        var pairs = await SqlCommands.ExecuteAsync(database, transaction,
            "DELETE FROM pair_session WHERE workspace_id = $workspace AND (from_person_id = $person OR to_person_id = $person)",
            person, cancellationToken).ConfigureAwait(false);
        var sessions = await SqlCommands.ExecuteAsync(database, transaction,
            "DELETE FROM person_session WHERE workspace_id = $workspace AND person_id = $person", person, cancellationToken).ConfigureAwait(false);
        return new HistoryDeleted(sessions, pairs, findings, patterns, suggestions);
    }

    /// <summary>
    /// Moves stored results from <paramref name="dropId"/> to <paramref name="keepId"/> for a merge.
    /// </summary>
    /// <exception cref="MergeConflictException">Both appear in one stored session.</exception>
    internal static async Task MovePersonAsync(
        StoreDatabase database, SqliteTransaction transaction, string workspaceId, string keepId, string dropId, string describeBoth,
        CancellationToken cancellationToken)
    {
        (string, object?)[] both = [("$workspace", workspaceId), ("$keep", keepId), ("$drop", dropId)];
        // A finding, pattern or suggestion kept from an earlier run can still name both after the speakers were linked
        // again. Each query counts sessions, so the message's count is the largest of them.
        long count = 0;
        foreach (var sql in new[]
        {
            "SELECT COUNT(*) FROM person_session kept JOIN person_session dropped ON kept.session_id = dropped.session_id "
            + "WHERE kept.workspace_id = $workspace AND kept.person_id = $keep AND dropped.person_id = $drop",
            "SELECT COUNT(DISTINCT finding.session_id) FROM finding_participant kept JOIN finding_participant dropped ON kept.finding_id = dropped.finding_id "
            + "JOIN finding ON finding.id = kept.finding_id WHERE kept.workspace_id = $workspace AND kept.person_id = $keep AND dropped.person_id = $drop",
            "SELECT COUNT(DISTINCT detected_pattern.session_id) FROM detected_pattern_participant kept "
            + "JOIN detected_pattern_participant dropped ON kept.pattern_id = dropped.pattern_id JOIN detected_pattern ON detected_pattern.id = kept.pattern_id "
            + "WHERE kept.workspace_id = $workspace AND kept.person_id = $keep AND dropped.person_id = $drop",
            "SELECT COUNT(DISTINCT suggestion.session_id) FROM suggestion_participant kept "
            + "JOIN suggestion_participant dropped ON kept.suggestion_id = dropped.suggestion_id JOIN suggestion ON suggestion.id = kept.suggestion_id "
            + "WHERE kept.workspace_id = $workspace AND kept.person_id = $keep AND dropped.person_id = $drop",
        })
        {
            using var shared = SqlCommands.Create(database, transaction, sql, both);
            count = Math.Max(count, Convert.ToInt64(await shared.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture));
        }

        if (count > 0)
        {
            throw new MergeConflictException(
                $"{describeBoth} both appear in {count} stored {(count == 1 ? "session" : "sessions")}, so their numbers there "
                + "can't be combined. They were two speakers in the same meeting; check that they are really one person.");
        }

        foreach (var sql in new[]
        {
            "UPDATE person_session SET person_id = $keep WHERE workspace_id = $workspace AND person_id = $drop",
            "UPDATE pair_session SET from_person_id = $keep WHERE workspace_id = $workspace AND from_person_id = $drop",
            "UPDATE pair_session SET to_person_id = $keep WHERE workspace_id = $workspace AND to_person_id = $drop",
            "UPDATE finding_participant SET person_id = $keep WHERE workspace_id = $workspace AND person_id = $drop",
            "UPDATE detected_pattern_participant SET person_id = $keep WHERE workspace_id = $workspace AND person_id = $drop",
            "UPDATE suggestion_participant SET person_id = $keep WHERE workspace_id = $workspace AND person_id = $drop",
            "UPDATE suggestion SET person_id = $keep WHERE workspace_id = $workspace AND person_id = $drop",
        })
        {
            await SqlCommands.ExecuteAsync(database, transaction, sql, both, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task SaveLensAsync(
        StoreDatabase database, SqliteTransaction transaction, string workspaceId, string sessionId, SessionToStore session,
        LensDefinition lens, LensResult result, IReadOnlySet<string> withdrawn, string now, CancellationToken cancellationToken)
    {
        // Replacing the lens run deletes its findings (cascade); other lenses' results stay.
        await SqlCommands.ExecuteAsync(database, transaction, "DELETE FROM lens_run WHERE session_id = $session AND lens_id = $lens",
            [("$session", sessionId), ("$lens", lens.Id)], cancellationToken).ConfigureAwait(false);
        await SqlCommands.ExecuteAsync(database, transaction,
            "INSERT INTO lens_run (session_id, lens_id, lens_version, model, status, attempts, dropped_findings, dropped_for_wording, "
            + "input_tokens, cache_read_tokens, cache_write_tokens, output_tokens, ran_at, answered_model, patterns_complete, consent_scope) "
            + "VALUES ($session, $lens, $version, $model, $status, $attempts, $dropped, $wording, $input, $cacheRead, $cacheWrite, $output, $ranAt, "
            + "$answered, $complete, $scope)",
            [("$session", sessionId), ("$lens", lens.Id), ("$version", lens.Version), ("$model", lens.Model),
             ("$status", result.Status.ToString().ToLowerInvariant()), ("$attempts", result.Attempts),
             ("$dropped", result.DroppedFindings), ("$wording", result.DroppedForWording), ("$input", result.Usage?.InputTokens),
             ("$cacheRead", result.Usage?.CacheReadTokens), ("$cacheWrite", result.Usage?.CacheWriteTokens), ("$output", result.Usage?.OutputTokens),
             ("$ranAt", now), ("$answered", result.AnsweredModel), ("$complete", PatternsComplete()),
             // The scope this run was checked under, so the MCP server needs it as well as the lens's current one (ADR 0013).
             ("$scope", ConsentNames.Of(lens.ConsentScope))],
            cancellationToken).ConfigureAwait(false);

        // Like interruption pairs, a pairs-scope finding or pattern is stored only when everyone it names consented to pairs.
        bool Storable(IReadOnlyList<string> participants) => !participants.Any(withdrawn.Contains)
            && (lens.ConsentScope != ConsentScope.Pairs || participants.All(session.PairsConsented.Contains));
        // Null when the detectors never looked; 0 when one of the patterns they found is left out.
        int? PatternsComplete() => result.Status != LensStatus.Completed || lens.Patterns.Count == 0
            ? null
            : result.Patterns.All(p => Storable(p.Participants)) ? 1 : 0;
        foreach (var finding in result.Findings.Where(f => Storable(f.Participants)))
        {
            var findingId = Guid.NewGuid().ToString("D");
            await SqlCommands.ExecuteAsync(database, transaction,
                "INSERT INTO finding (id, session_id, lens_id, code, confidence, evidence) VALUES ($id, $session, $lens, $code, $confidence, $evidence)",
                [("$id", findingId), ("$session", sessionId), ("$lens", lens.Id), ("$code", finding.Code),
                 ("$confidence", finding.Confidence.ToString().ToLowerInvariant()), ("$evidence", string.Join(' ', finding.Evidence))],
                cancellationToken).ConfigureAwait(false);
            // The index keeps the participants' order, so a reply keeps who replied (0) to whom (1).
            foreach (var (index, participant) in finding.Participants.Distinct(StringComparer.Ordinal).Index())
            {
                await SqlCommands.ExecuteAsync(database, transaction,
                    "INSERT INTO finding_participant (finding_id, workspace_id, person_id, participant_index) VALUES ($finding, $workspace, $person, $index)",
                    [("$finding", findingId), ("$workspace", workspaceId), ("$person", PersonId(session, participant)), ("$index", index)],
                    cancellationToken).ConfigureAwait(false);
            }
        }

        foreach (var pattern in result.Patterns.Where(p => Storable(p.Participants)))
        {
            var patternId = Guid.NewGuid().ToString("D");
            await SqlCommands.ExecuteAsync(database, transaction,
                "INSERT INTO detected_pattern (id, session_id, lens_id, detector, utterances) VALUES ($id, $session, $lens, $detector, $utterances)",
                [("$id", patternId), ("$session", sessionId), ("$lens", lens.Id), ("$detector", pattern.Detector),
                 ("$utterances", string.Join(' ', pattern.Utterances))],
                cancellationToken).ConfigureAwait(false);
            // The index keeps the order of first act.
            foreach (var (index, participant) in pattern.Participants.Distinct(StringComparer.Ordinal).Index())
            {
                await SqlCommands.ExecuteAsync(database, transaction,
                    "INSERT INTO detected_pattern_participant (pattern_id, workspace_id, person_id, participant_index) VALUES ($pattern, $workspace, $person, $index)",
                    [("$pattern", patternId), ("$workspace", workspaceId), ("$person", PersonId(session, participant)), ("$index", index)],
                    cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static async Task<Dictionary<string, List<StoredPattern>>> ReadPatternsAsync(
        StoreDatabase database, (string, object?)[] ids, CancellationToken cancellationToken)
    {
        var people = new Dictionary<string, List<Guid>>(StringComparer.Ordinal);
        using (var command = SqlCommands.Create(database, null,
            "SELECT detected_pattern_participant.pattern_id, detected_pattern_participant.person_id FROM detected_pattern_participant "
            + "JOIN detected_pattern ON detected_pattern.id = detected_pattern_participant.pattern_id WHERE detected_pattern.session_id = $session "
            + "AND detected_pattern_participant.workspace_id = $workspace ORDER BY detected_pattern_participant.participant_index", ids))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var patternId = reader.GetString(0);
                if (!people.TryGetValue(patternId, out var list))
                {
                    people[patternId] = list = [];
                }

                list.Add(Guid.Parse(reader.GetString(1)));
            }
        }

        var patterns = new Dictionary<string, List<StoredPattern>>(StringComparer.Ordinal);
        using (var command = SqlCommands.Create(database, null,
            "SELECT id, lens_id, detector, utterances FROM detected_pattern WHERE session_id = $session ORDER BY utterances, detector, id", ids))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var lensId = reader.GetString(1);
                if (!patterns.TryGetValue(lensId, out var list))
                {
                    patterns[lensId] = list = [];
                }

                list.Add(new StoredPattern(
                    reader.GetString(2), reader.GetString(3).Split(' ', StringSplitOptions.RemoveEmptyEntries),
                    people.TryGetValue(reader.GetString(0), out var who) ? who : []));
            }
        }

        return patterns;
    }

    private static async Task<Dictionary<string, List<StoredFinding>>> ReadFindingsAsync(
        StoreDatabase database, (string, object?)[] ids, CancellationToken cancellationToken)
    {
        var people = new Dictionary<string, List<Guid>>(StringComparer.Ordinal);
        using (var command = SqlCommands.Create(database, null,
            "SELECT finding_participant.finding_id, finding_participant.person_id FROM finding_participant "
            + "JOIN finding ON finding.id = finding_participant.finding_id WHERE finding.session_id = $session "
            + "AND finding_participant.workspace_id = $workspace ORDER BY finding_participant.participant_index, finding_participant.person_id", ids))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var findingId = reader.GetString(0);
                if (!people.TryGetValue(findingId, out var list))
                {
                    people[findingId] = list = [];
                }

                list.Add(Guid.Parse(reader.GetString(1)));
            }
        }

        var findings = new Dictionary<string, List<StoredFinding>>(StringComparer.Ordinal);
        using (var command = SqlCommands.Create(database, null,
            "SELECT id, lens_id, code, confidence, evidence FROM finding WHERE session_id = $session ORDER BY evidence, code, id", ids))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var lensId = reader.GetString(1);
                if (!findings.TryGetValue(lensId, out var list))
                {
                    findings[lensId] = list = [];
                }

                list.Add(new StoredFinding(
                    reader.GetString(2), Enum.Parse<FindingConfidence>(reader.GetString(3), ignoreCase: true),
                    reader.GetString(4).Split(' ', StringSplitOptions.RemoveEmptyEntries),
                    people.TryGetValue(reader.GetString(0), out var who) ? who : []));
            }
        }

        return findings;
    }

    private static string PersonId(SessionToStore session, string participantId) =>
        session.PersonIds.TryGetValue(participantId, out var person)
            ? person.ToString("D")
            : throw new ArgumentException($"Participant '{participantId}' has no person.", nameof(session));
}
