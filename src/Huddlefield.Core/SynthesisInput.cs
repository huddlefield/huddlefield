namespace Huddlefield.Core;

/// <summary>
/// What the synthesis call sees (ADR 0010): numbers and validated lens results computed in code, pseudonyms only, never
/// the transcript (rule 2). Built by <see cref="Synthesis.BuildInput"/>.
/// </summary>
/// <param name="People">Everyone's turn-taking numbers.</param>
/// <param name="Lenses">The completed lenses, in request order.</param>
/// <param name="NotCompleted">The lenses that gave no result, with their status only, so a missing lens is never read as
/// "nothing found".</param>
public sealed record SynthesisInput(
    IReadOnlyList<SynthesisPerson> People, IReadOnlyList<SynthesisLens> Lenses, IReadOnlyList<SynthesisNotCompleted>? NotCompleted = null)
{
    /// <summary>The lenses that gave no result; never null.</summary>
    public IReadOnlyList<SynthesisNotCompleted> NotCompleted { get; init; } = NotCompleted ?? [];

    /// <summary>The utterance ids an observation may cite: the examples' evidence and the patterns' utterances.</summary>
    public IReadOnlySet<string> CitableIds { get; } = Lenses
        .SelectMany(l => l.Examples.SelectMany(f => f.Evidence).Concat(l.Patterns.SelectMany(p => p.Utterances)))
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>The detector ids an observation may name.</summary>
    public IReadOnlySet<string> DetectedPatterns { get; } = Lenses
        .SelectMany(l => l.Patterns.Select(p => p.Detector))
        .ToHashSet(StringComparer.Ordinal);
}
