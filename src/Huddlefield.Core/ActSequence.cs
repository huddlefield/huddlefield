namespace Huddlefield.Core;

/// <summary>
/// A lens's findings as a sequence of acts (ADR 0009): pure functions over validated findings and utterance order,
/// used by the pattern detectors and the <see cref="LensView.SequencePatterns"/> view.
/// </summary>
public static class ActSequence
{
    /// <summary>
    /// The findings in transcript order of the utterance each one codes (its first evidence). Findings citing an
    /// utterance the session doesn't have are left out; validation has already dropped them.
    /// </summary>
    public static IReadOnlyList<LensFinding> Order(IReadOnlyList<string> utteranceIds, IReadOnlyList<LensFinding> findings)
    {
        ArgumentNullException.ThrowIfNull(utteranceIds);
        ArgumentNullException.ThrowIfNull(findings);
        var position = utteranceIds.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i, StringComparer.Ordinal);
        return
        [
            .. findings
                .Where(f => f.Evidence.Count > 0 && position.ContainsKey(f.Evidence[0]))
                .OrderBy(f => position[f.Evidence[0]]),
        ];
    }

    /// <summary>How often each code is directly followed by each code, over acts in transcript order.</summary>
    public static IReadOnlyDictionary<(string From, string To), int> Transitions(IReadOnlyList<LensFinding> orderedActs)
    {
        ArgumentNullException.ThrowIfNull(orderedActs);
        var counts = new Dictionary<(string From, string To), int>();
        for (var i = 1; i < orderedActs.Count; i++)
        {
            var key = (orderedActs[i - 1].Code, orderedActs[i].Code);
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }

        return counts;
    }
}
