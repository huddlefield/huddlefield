using Huddlefield.Core;

namespace Huddlefield.Store;

/// <summary>
/// One analysed session, ready to store. Holds numbers, codes and ids only, never transcript text.
/// </summary>
/// <param name="TranscriptSha256">SHA-256 of the transcript file, lower-case hex: the same file is the same session.</param>
/// <param name="Source">The transcript's file name.</param>
/// <param name="HeldOn">When the meeting took place; null keeps a re-run's stored date, or means today for a new session.</param>
/// <param name="TurnTaking">The session's turn-taking numbers, by participant id.</param>
/// <param name="PersonIds">Participant id → the linked person (ADR 0007).</param>
/// <param name="PairsConsented">Participant ids whose consent covers <c>pairs</c>; a pair row, or a finding of a
/// pairs-scope lens, is stored only when everyone it names is in it.</param>
/// <param name="Lenses">The lenses this run ran, each with its result; participants in findings are participant ids.</param>
public sealed record SessionToStore(
    string TranscriptSha256,
    string Source,
    DateOnly? HeldOn,
    TurnTakingResult TurnTaking,
    IReadOnlyDictionary<string, Guid> PersonIds,
    IReadOnlySet<string> PairsConsented,
    IReadOnlyList<(LensDefinition Lens, LensResult Result)> Lenses);
