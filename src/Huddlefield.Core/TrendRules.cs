using System.Globalization;

namespace Huddlefield.Core;

/// <summary>
/// Turns a person's stored history into trend lines, in code and never by a model (M3 Step 7). A condition is checked
/// per session; it is a pattern when it held in each of the person's latest 3 or more consecutive sessions, and
/// emerging when only in the latest 1–2 (A1), so a pattern ends as soon as the behaviour changes. Lines describe
/// behaviour, never the person (rule 4).
/// </summary>
public static class TrendRules
{
    /// <summary>Consecutive latest sessions that make a pattern.</summary>
    public const int PatternSessions = 3;

    /// <summary>Talk share at or above this many times the even share is "well above".</summary>
    public const double WellAboveEvenShare = 1.5;

    /// <summary>Talk share at or below this many times the even share is "well below".</summary>
    public const double WellBelowEvenShare = 0.5;

    /// <summary>Interruptions in one session that count as interrupting, or being interrupted, often.</summary>
    public const int Interruptions = 2;

    /// <summary>A code at or above this share of the person's coded acts in a session is "most of" them.</summary>
    public const double MostActs = 0.5;

    /// <summary>Fewest coded acts in a session for the act mix to count.</summary>
    public const int MinimumActs = 4;

    /// <param name="history">The person's stored sessions, oldest first.</param>
    public static IReadOnlyList<TrendLine> Evaluate(IReadOnlyList<PersonSessionHistory> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        var lines = new List<TrendLine>();

        Add(lines, history, s => s.SpeakingShare >= WellAboveEvenShare * Even(s), streak =>
            $"Speaks well above an even share: {When(streak)} ({Percent(streak.Select(s => s.SpeakingShare!.Value))} vs an even {Percent(streak.Select(Even))}).");
        Add(lines, history, s => s.SpeakingShare <= WellBelowEvenShare * Even(s), streak =>
            $"Speaks well below an even share: {When(streak)} ({Percent(streak.Select(s => s.SpeakingShare!.Value))} vs an even {Percent(streak.Select(Even))}).");
        Add(lines, history, s => s.InterruptionsGiven >= Interruptions, streak =>
            $"Interrupts others: {When(streak)} ({Times(streak.Select(s => s.InterruptionsGiven))} per session).");
        Add(lines, history, s => s.InterruptionsReceived >= Interruptions, streak =>
            $"Is interrupted: {When(streak)} ({Times(streak.Select(s => s.InterruptionsReceived))} per session).");

        // Act mix per lens, only over sessions coded by the person's latest version of it (E1) and by the model that
        // answered that latest run (M4 Step 2, C1): a prompt or model change makes codes incomparable, and sessions
        // the lens didn't run on are not evidence either way.
        foreach (var lensId in history.SelectMany(s => s.Lenses).Select(l => l.LensId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var latest = ComparableRuns.Latest(history.Select(s => s.Lenses), lensId)!;
            var (version, model) = (latest.LensVersion, latest.Model);
            var coded = history
                .Select(s => (Session: s, Run: ComparableRuns.In(s.Lenses, latest)))
                .Where(x => x.Run is not null)
                .ToList();
            var codes = coded.SelectMany(x => x.Run!.Codes.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
            foreach (var code in codes)
            {
                var streak = Streak(coded, x => x.Run!.Total >= MinimumActs && x.Run.Codes.GetValueOrDefault(code) >= MostActs * x.Run.Total);
                if (streak.Count > 0)
                {
                    var shares = streak.Select(x => (double)x.Run!.Codes[code] / x.Run.Total);
                    var by = model is null ? "" : $", {model}";
                    lines.Add(Line(streak.Count,
                        $"Most coded acts are '{code}' ({lensId} v{version.ToString(CultureInfo.InvariantCulture)}{by}): {When(streak, "coded ")} ({Percent(shares)} of coded acts)."));
                }
            }
        }

        return [.. lines.OrderBy(l => l.Strength)];
    }

    private static double Even(PersonSessionHistory session) => 1.0 / session.People;

    private static void Add(
        List<TrendLine> lines, IReadOnlyList<PersonSessionHistory> history, Func<PersonSessionHistory, bool> holds,
        Func<IReadOnlyList<PersonSessionHistory>, string> describe)
    {
        var streak = Streak(history, holds);
        if (streak.Count > 0)
        {
            lines.Add(Line(streak.Count, describe(streak)));
        }
    }

    private static TrendLine Line(int sessions, string description) =>
        new(sessions >= PatternSessions ? TrendStrength.Pattern : TrendStrength.Emerging, sessions, description);

    // The latest consecutive items for which the condition holds, oldest first.
    private static List<T> Streak<T>(IReadOnlyList<T> items, Func<T, bool> holds)
    {
        var streak = new List<T>();
        for (var i = items.Count - 1; i >= 0 && holds(items[i]); i--)
        {
            streak.Insert(0, items[i]);
        }

        return streak;
    }

    // "latest session", "latest 2 sessions", "4 sessions in a row"; act lines say "coded sessions", because sessions the
    // lens didn't run on are skipped rather than counted.
    private static string When<T>(IReadOnlyCollection<T> streak, string kind = "") => streak.Count switch
    {
        1 => $"latest {kind}session",
        2 => $"latest 2 {kind}sessions",
        _ => $"{streak.Count.ToString(CultureInfo.InvariantCulture)} {kind}sessions in a row",
    };

    // "48–61 %", or "25 %" when every session had the same value.
    private static string Range(IEnumerable<double> values, string unit)
    {
        var list = values.ToList();
        var (low, high) = (list.Min().ToString("0", CultureInfo.InvariantCulture), list.Max().ToString("0", CultureInfo.InvariantCulture));
        return (low == high ? low : $"{low}–{high}") + unit;
    }

    private static string Percent(IEnumerable<double> shares) => Range(shares.Select(s => s * 100), " %");

    private static string Times(IEnumerable<int> counts)
    {
        var list = counts.ToList();
        return Range(list.Select(c => (double)c), list.Max() == 1 ? " time" : " times");
    }
}
