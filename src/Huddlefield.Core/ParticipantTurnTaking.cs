namespace Huddlefield.Core;

/// <summary>
/// Turn-taking metrics for one participant in one session. See <see cref="TurnTakingMetrics"/> for definitions.
/// </summary>
/// <param name="ParticipantId">The participant these numbers describe.</param>
/// <param name="SpeakingSeconds">Sum of utterance durations; untimed utterances are skipped.</param>
/// <param name="SpeakingShare">Share of all speaking seconds (0–1), or null when the session has no timing.</param>
/// <param name="Words">Number of words spoken.</param>
/// <param name="WordShare">Share of all words (0–1), or null when the session has no words.</param>
/// <param name="Turns">Runs of consecutive utterances by this participant.</param>
/// <param name="InterruptionsGiven">Times this participant started while someone else was speaking.</param>
/// <param name="InterruptionsReceived">Times someone started while this participant was speaking.</param>
/// <param name="Questions">Utterances containing a question mark.</param>
public sealed record ParticipantTurnTaking(
    string ParticipantId,
    double SpeakingSeconds,
    double? SpeakingShare,
    int Words,
    double? WordShare,
    int Turns,
    int InterruptionsGiven,
    int InterruptionsReceived,
    int Questions);
