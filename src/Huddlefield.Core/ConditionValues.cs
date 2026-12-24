namespace Huddlefield.Core;

/// <summary>
/// A playbook condition's value in one stored session, shared by <see cref="PlaybookMatcher"/> (does the trigger hold?)
/// and <see cref="SuggestionCheck"/> (did the check move?), so both read the same number from the same data.
/// </summary>
internal static class ConditionValues
{
    /// <summary>The person's turn-taking number; null for the speaking share of a session without timing.</summary>
    public static double? Metric(TriggerMetric metric, PersonSessionHistory session) => metric switch
    {
        TriggerMetric.SpeakingShareVsEven => session.SpeakingShare * session.People,
        TriggerMetric.InterruptionsGiven => session.InterruptionsGiven,
        TriggerMetric.InterruptionsReceived => session.InterruptionsReceived,
        TriggerMetric.Questions => session.Questions,
        TriggerMetric.Turns => session.Turns,
        _ => throw new ArgumentOutOfRangeException(nameof(metric), metric, "Unknown trigger metric."),
    };

    /// <summary>The share of the run's acts that carry <paramref name="code"/>; null without a run or with fewer than
    /// <paramref name="minActs"/> acts.</summary>
    public static double? CodeShare(LensCodeCounts? run, string code, int minActs) =>
        run is null || run.Total < minActs ? null : (double)run.Codes.GetValueOrDefault(code) / run.Total;

    /// <summary>The loaded lenses that opt into <paramref name="detector"/>, in id order.</summary>
    public static List<string> Finders(string detector, IReadOnlyCollection<LensDefinition> lenses) =>
        [.. lenses.Where(l => l.Patterns.Contains(detector, StringComparer.Ordinal))
            .Select(l => l.Id).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>
    /// How many of the run's <paramref name="detector"/> patterns are counted (all their people pass
    /// <paramref name="counted"/>), and whether that is the session's full count: the run looked for every pattern
    /// and none was left out. Otherwise it is a lower bound.
    /// </summary>
    public static (int Kept, bool Exact) PatternCount(string detector, LensPatternRun run, Func<Guid, bool> counted)
    {
        var found = run.Patterns.Where(p => p.Detector == detector).ToList();
        // A pattern with no stored people has nobody whose consent covers it, so it is left out like a refused one.
        var kept = found.Count(p => p.People.Count > 0 && p.People.All(counted));
        return (kept, run.Complete == true && kept == found.Count);
    }
}
