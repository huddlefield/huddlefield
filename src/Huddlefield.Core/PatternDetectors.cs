namespace Huddlefield.Core;

/// <summary>
/// The catalogue of named pattern detectors a lens can opt into with lens.json <c>patterns</c> (ADR 0009). A new
/// detector is a code change and a review.
/// </summary>
public static class PatternDetectors
{
    public static IReadOnlyList<PatternDetector> All { get; } =
    [
        ActionModePatterns.UntestedAgreement,
        ActionModePatterns.ProposalObjectionLoop,
        ActionModePatterns.UnansweredProposals,
        ActionModePatterns.PassedOverObservation,
    ];

    /// <summary>The detector with this id, or null.</summary>
    public static PatternDetector? Find(string id) => All.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.Ordinal));

    /// <summary>Runs the named detectors, in the order given, over acts in transcript order.</summary>
    /// <exception cref="ArgumentException">A name is not in the catalogue; the loader rejects it first.</exception>
    public static IReadOnlyList<DetectedPattern> Detect(IReadOnlyList<string> detectorIds, IReadOnlyList<LensFinding> orderedActs)
    {
        ArgumentNullException.ThrowIfNull(detectorIds);
        ArgumentNullException.ThrowIfNull(orderedActs);
        return
        [
            .. detectorIds.SelectMany(id =>
                (Find(id) ?? throw new ArgumentException($"Unknown pattern detector '{id}'.", nameof(detectorIds))).Find(orderedActs)),
        ];
    }
}
