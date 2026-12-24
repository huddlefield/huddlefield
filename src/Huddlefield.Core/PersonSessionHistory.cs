namespace Huddlefield.Core;

/// <summary>
/// One stored session from one person's point of view: the numbers trends are computed from (M3 Step 7).
/// </summary>
/// <param name="SessionId">The stored session.</param>
/// <param name="HeldOn">When the meeting took place; histories are ordered by it.</param>
/// <param name="Source">The transcript's file name.</param>
/// <param name="People">How many speakers the transcript had when it was analysed (<c>session.people</c>); the even
/// share is 1 / People. A later withdrawal doesn't change it, so past values and stored checks stay put.</param>
/// <param name="SpeakingShare">Their share of speaking time (0–1), or null when the session had no timing.</param>
/// <param name="Turns">Their turns.</param>
/// <param name="InterruptionsGiven">Times they started while someone else was speaking.</param>
/// <param name="InterruptionsReceived">Times someone started while they were speaking.</param>
/// <param name="Questions">Their utterances with a question mark.</param>
/// <param name="Lenses">The completed lens runs in this session, with how many findings of each code name them.</param>
public sealed record PersonSessionHistory(
    Guid SessionId,
    DateOnly HeldOn,
    string Source,
    int People,
    double? SpeakingShare,
    int Turns,
    int InterruptionsGiven,
    int InterruptionsReceived,
    int Questions,
    IReadOnlyList<LensCodeCounts> Lenses);
