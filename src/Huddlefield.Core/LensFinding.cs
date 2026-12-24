namespace Huddlefield.Core;

/// <summary>
/// One observation by a lens. Describes behaviour, never personality or diagnoses (rule 4).
/// </summary>
/// <param name="Code">A code from the lens framework (e.g. move, follow).</param>
/// <param name="Participants">Pseudonyms from the model; participant ids once re-identified, so two people with the
/// same display label stay apart.</param>
/// <param name="Evidence">Utterance ids that support the finding; never empty after validation (rule 3).</param>
/// <param name="Rationale">Short reason; may mention pseudonyms, which re-identification replaces.</param>
/// <param name="Confidence">How sure the lens is.</param>
public sealed record LensFinding(
    string Code,
    IReadOnlyList<string> Participants,
    IReadOnlyList<string> Evidence,
    string Rationale,
    FindingConfidence Confidence);
