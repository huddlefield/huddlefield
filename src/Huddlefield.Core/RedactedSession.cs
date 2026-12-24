namespace Huddlefield.Core;

/// <summary>
/// The only form of a session that may be sent to a model (rule 2). Built by the privacy step from a
/// validated <see cref="Session"/>; display labels, title, source, session id and adapter warnings are
/// deliberately absent.
/// </summary>
/// <param name="Participants">Participants in pseudonym order.</param>
/// <param name="Utterances">Utterances in transcript order.</param>
/// <param name="ContextUtterances">For a chunk of a long session (<see cref="SessionChunks"/>): how many of the first
/// utterances come from the chunk before, for the model to read but not code. 0 for a whole session.</param>
public sealed record RedactedSession(
    IReadOnlyList<RedactedParticipant> Participants,
    IReadOnlyList<RedactedUtterance> Utterances,
    int ContextUtterances = 0)
{
    /// <summary>The utterances this session or chunk codes: all but its leading context.</summary>
    public IEnumerable<RedactedUtterance> CodedUtterances => Utterances.Skip(ContextUtterances);
}
