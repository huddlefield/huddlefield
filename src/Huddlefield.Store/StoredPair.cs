namespace Huddlefield.Store;

/// <summary>
/// How often one person interrupted another in a session (ordered: From → To).
/// </summary>
internal sealed record StoredPair(Guid From, Guid To, int Interruptions);
