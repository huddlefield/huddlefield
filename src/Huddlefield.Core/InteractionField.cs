using System.Text.RegularExpressions;

namespace Huddlefield.Core;

/// <summary>
/// Positions in the interaction field (after Bales &amp; Cohen's three dimensions), computed in code from the coded acts
/// for the <see cref="LensView.PositionPlot"/> view (ADR 0009). Every kept act counts once, whatever its confidence,
/// as in act-by-act scoring: how strongly someone leans shows as how often.
/// </summary>
public static partial class InteractionField
{
    /// <summary>Fewest coded acts for a position that is not tentative: below it, one act moves a dimension by 25 % or more.</summary>
    public const int FewestActs = 5;

    private const string Average = "AVE";

    /// <summary>
    /// The direction a code takes on each dimension: +1 for U, P or F, −1 for D, N or B, 0 for neutral. Null when the
    /// code is not a direction (AVE, or poles in the order U/D, P/N, F/B).
    /// </summary>
    public static (int Floor, int Inclusion, int Task)? Direction(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (code == Average)
        {
            return (0, 0, 0);
        }

        var match = Code().Match(code);
        return match.Success && code.Length > 0
            ? (Pole(match.Groups[1].Value, "U"), Pole(match.Groups[2].Value, "P"), Pole(match.Groups[3].Value, "F"))
            : null;
    }

    /// <summary>Each participant's position, by participant id, over the kept findings.</summary>
    /// <exception cref="ArgumentException">A finding's code is not a direction; the loader stops such a lens.</exception>
    public static IReadOnlyDictionary<string, FieldPosition> Positions(IReadOnlyList<LensFinding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        var positions = new Dictionary<string, FieldPosition>(StringComparer.Ordinal);
        foreach (var finding in findings)
        {
            var (floor, inclusion, task) = Direction(finding.Code)
                ?? throw new ArgumentException($"Code '{finding.Code}' is not an interaction-field direction.", nameof(findings));
            foreach (var participant in finding.Participants)
            {
                var p = positions.GetValueOrDefault(participant)
                    ?? new FieldPosition(participant, 0, new FieldScore(0, 0), new FieldScore(0, 0), new FieldScore(0, 0));
                positions[participant] = p with
                {
                    Acts = p.Acts + 1,
                    Floor = Add(p.Floor, floor),
                    Inclusion = Add(p.Inclusion, inclusion),
                    Task = Add(p.Task, task),
                };
            }
        }

        return positions;
    }

    private static int Pole(string letter, string toward) => letter.Length == 0 ? 0 : letter == toward ? 1 : -1;

    private static FieldScore Add(FieldScore score, int pole) => pole switch
    {
        > 0 => score with { Toward = score.Toward + 1 },
        < 0 => score with { Away = score.Away + 1 },
        _ => score,
    };

    [GeneratedRegex(@"^([UD]?)([PN]?)([FB]?)\z", RegexOptions.CultureInvariant)]
    private static partial Regex Code();
}
