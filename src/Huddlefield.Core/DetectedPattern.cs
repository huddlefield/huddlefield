namespace Huddlefield.Core;

/// <summary>
/// A stuck pattern a detector found in one lens's validated findings (ADR 0009). It names a sequence of acts, never
/// a person's character (rule 4); the model never detects it.
/// </summary>
/// <param name="Detector">The detector id, e.g. action-modes.untested_agreement.</param>
/// <param name="Utterances">The coded utterances that make up the pattern, in transcript order.</param>
/// <param name="Participants">Who spoke in it, in order of first act: pseudonyms before re-identification,
/// participant ids after.</param>
public sealed record DetectedPattern(string Detector, IReadOnlyList<string> Utterances, IReadOnlyList<string> Participants);
