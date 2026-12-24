namespace Huddlefield.Core;

/// <summary>
/// Matches playbook triggers against stored data, in code and never by a model (ADR 0012, M5 Step 4): the same data
/// always flags the same entries.
/// </summary>
/// <remarks>
/// Each condition has a value per session, or none when it can't be evaluated there: no timing for the speaking share;
/// a lens not run at its latest version and model, or with fewer than the condition's minimum acts; patterns never
/// looked for, or a partial count below the threshold (a partial count is a lower bound, so it can show "at least" but
/// not "fewer"). A session where any condition has no value is skipped. An entry matches when every condition held in
/// each of the latest <see cref="PlaybookTrigger.Sessions"/> sessions that remain and the current session is the newest
/// of them, so a suggestion is always about the meeting just analysed (Step 4, A1). It also needs no later stored meeting
/// that <see cref="SuggestionCheck"/> would judge it by, even one the trigger can't be evaluated in (M5 close; M6 Step
/// 0): an older meeting analysed late doesn't match.
/// Consent (rule 5; Step 4, B1): a person entry needs that person's current <c>suggestions_about_me</c> and
/// <c>role_profile</c> (it reads their trend); a group entry counts only the patterns whose people all currently grant
/// <c>group</c>, and a session with a pattern left out that way has a partial count.
/// In the current session, lens evidence counts only from lenses that completed in this run: a re-run without a lens
/// keeps its earlier stored run, which must not re-match the same streak.
/// </remarks>
public static class PlaybookMatcher
{
    /// <param name="entries">The loaded playbook.</param>
    /// <param name="lenses">Every loaded lens, to know which lenses find each pattern.</param>
    /// <param name="currentSession">The session just analysed and stored.</param>
    /// <param name="currentLenses">The lenses that completed in this run.</param>
    /// <param name="people">The current session's participants, in participant order.</param>
    /// <param name="group">Every stored session of the team, oldest first.</param>
    /// <param name="consents">Person id → the scopes of their current consent; absent means none.</param>
    /// <returns>Matches in entry id order, person entries in participant order.</returns>
    public static IReadOnlyList<PlaybookMatch> Match(
        IReadOnlyList<PlaybookEntry> entries,
        IReadOnlyCollection<LensDefinition> lenses,
        Guid currentSession,
        IReadOnlySet<string> currentLenses,
        IReadOnlyList<PersonHistory> people,
        IReadOnlyList<GroupSessionHistory> group,
        IReadOnlyDictionary<Guid, IReadOnlySet<ConsentScope>> consents)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(lenses);
        ArgumentNullException.ThrowIfNull(currentLenses);
        ArgumentNullException.ThrowIfNull(people);
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(consents);

        bool Grants(Guid person, ConsentScope scope) => consents.TryGetValue(person, out var scopes) && scopes.Contains(scope);
        bool Fresh(Guid session, string lens) => session != currentSession || currentLenses.Contains(lens);

        // A later meeting the trigger skipped can still be one the success check reads (a later session without the
        // lens has the metric): a suggestion made now would be judged at once by a meeting held before it, so there is
        // no match. Nor when the look-back would close it at once (the streak ran on a lens version or model later runs
        // won't use): the call would be paid for nothing. The look-back's own rule decides, so the two can't drift.
        // A group match is tested with the lenses it will be stored with, so the look-back reads the same lens.
        bool CheckableLater(PlaybookEntry entry, Guid? person, IReadOnlyList<PersonSessionHistory> target, IReadOnlyList<string>? patternLenses = null) =>
            SuggestionCheck.Evaluate(new SuggestionToCheck(currentSession, person, entry.Id, entry.Version, patternLenses), entry, lenses, target, group, consents)
                is { } outcome && (outcome.CheckSessionId is not null || outcome.Status == SuggestionStatus.Closed);

        var matches = new List<PlaybookMatch>();
        foreach (var entry in entries.OrderBy(e => e.Id, StringComparer.Ordinal))
        {
            var trigger = entry.Trigger;
            if (trigger.Person is { } conditions)
            {
                foreach (var person in people)
                {
                    if (!SuggestionConsent.AllowsAboutPerson(consents.GetValueOrDefault(person.PersonId)))
                    {
                        continue;
                    }

                    var evaluate = PersonValues(conditions, person.Sessions, Fresh);
                    if (Streak(person.Sessions, trigger.Sessions, currentSession, s => s.SessionId, s => s.HeldOn, evaluate,
                        values => PersonHolds(conditions, values)) is { } sessions
                        && !CheckableLater(entry, person.PersonId, person.Sessions))
                    {
                        matches.Add(new PlaybookMatch(entry, person.PersonId, sessions));
                    }
                }
            }
            else if (trigger.Group is { } groupConditions)
            {
                var runs = GroupRuns(groupConditions, lenses, group, Fresh);
                IReadOnlyList<double?> Evaluate(GroupSessionHistory session) =>
                    [.. runs(session).Zip(groupConditions.Patterns, (run, c) => run is null ? null : PatternCount(c, run, p => Grants(p, ConsentScope.Group)))];
                if (Streak(group, trigger.Sessions, currentSession, s => s.SessionId, s => s.HeldOn, Evaluate,
                    values => values.Zip(groupConditions.Patterns).All(x => x.First >= x.Second.MinCount)) is { } sessions)
                {
                    // The current session held, so every condition had a counted run there.
                    var current = group.Last(s => s.SessionId == currentSession);
                    List<string> counted = [.. runs(current).Select(run => run?.LensId
                        ?? throw new InvalidOperationException("A group streak ended at the current session without a counted run."))];
                    if (!CheckableLater(entry, null, [], counted))
                    {
                        matches.Add(new PlaybookMatch(entry, null, sessions, counted));
                    }
                }
            }
        }

        return matches;
    }

    // The latest `needed` evaluable sessions, oldest first, if the conditions held in all of them and the current
    // session is the newest of them; otherwise null.
    private static List<MatchedSession>? Streak<T>(
        IReadOnlyList<T> sessions, int needed, Guid current, Func<T, Guid> id, Func<T, DateOnly> heldOn,
        Func<T, IReadOnlyList<double?>> evaluate, Func<IReadOnlyList<double>, bool> holds)
    {
        var streak = new List<MatchedSession>();
        for (var i = sessions.Count - 1; i >= 0 && streak.Count < needed; i--)
        {
            var values = evaluate(sessions[i]);
            if (values.Any(v => v is null))
            {
                continue;
            }

            List<double> known = [.. values.Select(v => v!.Value)];
            if (!holds(known))
            {
                return null;
            }

            streak.Insert(0, new MatchedSession(id(sessions[i]), heldOn(sessions[i]), known));
        }

        return streak.Count == needed && streak[^1].SessionId == current ? streak : null;
    }

    private static bool PersonHolds(PersonConditions conditions, IReadOnlyList<double> values)
    {
        var thresholds = conditions.Metrics.Select(c => (c.Op, c.Value)).Concat(conditions.LensCodes.Select(c => (c.Op, Value: c.Share)));
        return values.Zip(thresholds).All(x => x.Second.Op == ConditionOp.AtLeast ? x.First >= x.Second.Value : x.First <= x.Second.Value);
    }

    private static Func<PersonSessionHistory, IReadOnlyList<double?>> PersonValues(
        PersonConditions conditions, IReadOnlyList<PersonSessionHistory> history, Func<Guid, string, bool> fresh)
    {
        // Codes compare only runs of the person's latest version of the lens and the model that answered it, as in
        // TrendRules: a prompt or model change makes codes incomparable.
        var latest = conditions.LensCodes.Select(c => c.Lens).Distinct(StringComparer.Ordinal).ToDictionary(
            lens => lens, lens => ComparableRuns.Latest(history.Select(s => s.Lenses), lens), StringComparer.Ordinal);

        return session =>
        [
            .. conditions.Metrics.Select(c => ConditionValues.Metric(c.Metric, session)),
            .. conditions.LensCodes.Select(c => ConditionValues.CodeShare(
                fresh(session.SessionId, c.Lens) ? ComparableRuns.In(session.Lenses, latest[c.Lens]) : null, c.Code, c.MinActs)),
        ];
    }

    // Per pattern condition, in trigger order: the run a session's count comes from, or null when none can be counted.
    private static Func<GroupSessionHistory, IReadOnlyList<LensPatternRun?>> GroupRuns(
        GroupConditions conditions, IReadOnlyCollection<LensDefinition> lenses, IReadOnlyList<GroupSessionHistory> history,
        Func<Guid, string, bool> fresh)
    {
        // The lenses that opt into a detector, in id order. A session's count comes from the first of them that ran
        // there at its latest version and model in the team's history and looked for patterns: one lens's count, never
        // a sum over lenses that saw the same stretch, and a lens the team never runs doesn't block the others.
        var finders = conditions.Patterns.Select(c => c.Detector).Distinct(StringComparer.Ordinal).ToDictionary(
            detector => detector,
            detector => ConditionValues.Finders(detector, lenses),
            StringComparer.Ordinal);
        var latest = finders.Values.SelectMany(ids => ids).Distinct(StringComparer.Ordinal).ToDictionary(
            lens => lens, lens => ComparableRuns.Latest(history.Select(s => s.Lenses), lens), StringComparer.Ordinal);

        return session =>
        [
            .. conditions.Patterns.Select(c => finders[c.Detector]
                .Where(lens => fresh(session.SessionId, lens))
                .Select(lens => ComparableRuns.In(session.Lenses, latest[lens]))
                .FirstOrDefault(run => run?.Complete is not null)),
        ];
    }

    // A lower bound still shows "at least" when it reaches the threshold.
    private static double? PatternCount(PatternCondition condition, LensPatternRun run, Func<Guid, bool> counted) =>
        ConditionValues.PatternCount(condition.Detector, run, counted) is var (kept, exact) && (exact || kept >= condition.MinCount)
            ? kept
            : null;
}
