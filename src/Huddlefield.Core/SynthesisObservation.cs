namespace Huddlefield.Core;

/// <summary>
/// One point of the summary (ADR 0010): a description of what the lenses found, tied to its evidence.
/// </summary>
/// <param name="Text">At most 300 characters; pseudonyms before re-identification, names after.</param>
/// <param name="Participants">Who it is about: pseudonyms before re-identification, participant ids after.</param>
/// <param name="Evidence">Cited utterance ids, each one sent in the input.</param>
/// <param name="Pattern">The detected pattern it describes, or null.</param>
public sealed record SynthesisObservation(string Text, IReadOnlyList<string> Participants, IReadOnlyList<string> Evidence, string? Pattern);
