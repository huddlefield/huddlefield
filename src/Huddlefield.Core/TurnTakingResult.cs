namespace Huddlefield.Core;

/// <summary>
/// Turn-taking metrics for a whole session.
/// </summary>
/// <param name="TotalSpeakingSeconds">Sum of all timed utterance durations.</param>
/// <param name="TotalWords">Sum of all words.</param>
/// <param name="Participants">One entry per participant, in the session's participant order.</param>
/// <param name="Interruptions">Every interruption, in transcript order.</param>
/// <param name="LengthSeconds">From the first timed utterance's start to the last end, pauses included; null when nothing
/// is timed.</param>
public sealed record TurnTakingResult(
    double TotalSpeakingSeconds,
    int TotalWords,
    IReadOnlyList<ParticipantTurnTaking> Participants,
    IReadOnlyList<Interruption> Interruptions,
    double? LengthSeconds = null);
