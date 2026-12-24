namespace Huddlefield.Core;

/// <summary>
/// The role a participant plays in the conversation. Set by code or the coach, never by a model.
/// </summary>
public enum ConversationRole
{
    Unknown,
    Facilitator,
    Member,
    Observer,
}
