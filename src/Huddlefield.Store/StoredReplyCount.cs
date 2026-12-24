namespace Huddlefield.Store;

/// <summary>
/// How often one person replied to another with one reply code in a session (ordered: From → To).
/// </summary>
internal sealed record StoredReplyCount(Guid From, Guid To, string Code, int Count);
