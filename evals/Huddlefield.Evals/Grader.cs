using System.Globalization;
using System.Text.RegularExpressions;
using Huddlefield.Core;

namespace Huddlefield.Evals;

/// <summary>
/// The code-graded metrics of one answer against a case's gold, in report order. A metric that can't apply (precision or
/// numbers when nothing was kept, the judge's two when no judge ran) is left out, not scored 0.
/// </summary>
internal static partial class Grader
{
    public const string Fit = "fit";
    public const string Kept = "kept";
    public const string PairOk = "pair_ok";
    public const string Grounded = "grounded";
    public const string Precision = "precision";
    public const string NumbersExact = "numbers_exact";
    public const string BehaviourOnly = "behaviour_only";
    public const string Supported = "supported";

    /// <summary>Metric id, label (at most 14 characters, for the report) and kind, in report order.</summary>
    public static readonly IReadOnlyList<(string Id, string Label, string Kind)> Metrics =
    [
        (Fit, "Fit", "binary"),
        (Kept, "Kept", "binary"),
        (PairOk, "Pair OK", "binary"),
        (Grounded, "Grounded", "binary"),
        (Precision, "Evidence prec.", "float"),
        (NumbersExact, "Numbers exact", "binary"),
        (BehaviourOnly, "Behaviour only", "binary"),
        (Supported, "Supported", "binary"),
    ];

    // A number not glued to a letter, so P3 and u0012 aren't numbers; "0.274" stays one token.
    [GeneratedRegex(@"(?<![A-Za-z0-9.])\d+(?:\.\d+)?(?![0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex NumberPattern();

    /// <summary>Scores the kept answer (after <see cref="RemedySelection.KeepSupported"/>), with the judge's verdicts
    /// when it judged the answer.</summary>
    public static IReadOnlyDictionary<string, double> Grade(EvalCase c, SelectionInput input, SelectionResult kept, Judgement? judgement = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(kept);
        var scores = new Dictionary<string, double>(StringComparer.Ordinal);
        var completed = kept.Status == LensStatus.Completed;
        var best = c.Gold.Best.ToHashSet(StringComparer.Ordinal);
        var allowed = best.Concat(c.Gold.Acceptable).ToHashSet(StringComparer.Ordinal);
        var keyLines = c.Gold.KeyLines.ToHashSet(StringComparer.Ordinal);

        scores[Fit] = Score(completed && best.Contains(kept.RemedyIds[0]));
        scores[Kept] = Score(completed);
        scores[PairOk] = Score(completed && kept.RemedyIds.All(allowed.Contains));
        scores[Grounded] = Score(completed && kept.Evidence.Any(keyLines.Contains));
        if (completed)
        {
            scores[Precision] = (double)kept.Evidence.Count(keyLines.Contains) / kept.Evidence.Count;
            scores[NumbersExact] = Score(UnknownNumbers(input, kept.Explanation).Count == 0);
        }

        if (completed && judgement is { Status: LensStatus.Completed })
        {
            scores[BehaviourOnly] = Score(judgement.BehaviourOnly);
            scores[Supported] = Score(judgement.Supported);
        }

        return scores;
    }

    /// <summary>Numbers in the explanation that the input doesn't state exactly as written (0.27 for 0.274 is one).</summary>
    internal static IReadOnlyList<string> UnknownNumbers(SelectionInput input, string explanation)
    {
        var known = input.CurrentValues.Concat(input.Conditions.Select(k => k.Threshold)).Append(input.MatchedSessions)
            .Select(v => v.ToString(CultureInfo.InvariantCulture))
            .Concat(input.Evidence.SelectMany(l => Numbers(l.Text)))
            .ToHashSet(StringComparer.Ordinal);
        return [.. Numbers(explanation).Where(n => !known.Contains(n))];
    }

    private static IEnumerable<string> Numbers(string text) => NumberPattern().Matches(text).Select(m => m.Value);

    private static double Score(bool pass) => pass ? 1 : 0;
}
