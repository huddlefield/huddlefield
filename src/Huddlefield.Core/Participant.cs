namespace Huddlefield.Core;

/// <summary>
/// A person in a session.
/// </summary>
/// <param name="Id">Stable id within the session; utterances reference it.</param>
/// <param name="DisplayLabel">The label the source used, which may be a real name. Never sent to a model.</param>
/// <param name="Pseudonym">P1, P2… Null until the privacy step assigns it.</param>
/// <param name="Role">Conversation role; <see cref="ConversationRole.Unknown"/> until the coach sets it.</param>
public sealed record Participant(string Id, string DisplayLabel, string? Pseudonym, ConversationRole Role)
{
    /// <summary>
    /// Id adapters use for speech they cannot attribute. Its label is not a name, so it is never redacted from text.
    /// </summary>
    public const string UnknownSpeakerId = "unknown";
}
