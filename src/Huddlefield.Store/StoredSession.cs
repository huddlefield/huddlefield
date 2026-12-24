using Huddlefield.Core;

namespace Huddlefield.Store;

/// <summary>
/// A session as stored: its totals, each person's numbers, the pair rows and the lens runs.
/// </summary>
/// <param name="Id">The session id.</param>
/// <param name="TranscriptSha256">SHA-256 of the transcript file.</param>
/// <param name="Source">The transcript's file name.</param>
/// <param name="HeldOn">When the meeting took place.</param>
/// <param name="TotalSpeakingSeconds">Anonymous team total; kept when a person withdraws.</param>
/// <param name="TotalWords">Anonymous team total; kept when a person withdraws.</param>
/// <param name="People">Each person's numbers; <see cref="ParticipantTurnTaking.ParticipantId"/> holds the person id.</param>
/// <param name="Pairs">Interruptions per ordered pair of people who both consented to pairs.</param>
/// <param name="LensRuns">The latest result of each lens run on this session.</param>
internal sealed record StoredSession(
    Guid Id,
    string TranscriptSha256,
    string Source,
    DateOnly HeldOn,
    double TotalSpeakingSeconds,
    int TotalWords,
    IReadOnlyList<ParticipantTurnTaking> People,
    IReadOnlyList<StoredPair> Pairs,
    IReadOnlyList<StoredLensRun> LensRuns);
