namespace Huddlefield.Core;

/// <summary>
/// One contiguous turn of speech by one participant.
/// </summary>
/// <param name="Id">Evidence id such as u0001; lens findings cite it.</param>
/// <param name="ParticipantId">The <see cref="Participant.Id"/> of the speaker.</param>
/// <param name="StartSeconds">Offset from the start of the session, or null when the source has no timing.</param>
/// <param name="EndSeconds">Offset from the start of the session, or null when the source has no timing.</param>
/// <param name="Text">What was said.</param>
/// <param name="Overlap">True when timing shows this utterance started before the previous one ended.</param>
public sealed record Utterance(
    string Id,
    string ParticipantId,
    double? StartSeconds,
    double? EndSeconds,
    string Text,
    bool Overlap);
