namespace Huddlefield.Core;

/// <summary>
/// A participant as a model may see them: a pseudonym and a role, nothing that identifies the person.
/// </summary>
/// <param name="Pseudonym">P1, P2… in order of first speaking.</param>
/// <param name="Role">Conversation role.</param>
public sealed record RedactedParticipant(string Pseudonym, ConversationRole Role);
