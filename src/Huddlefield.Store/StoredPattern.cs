namespace Huddlefield.Store;

/// <summary>
/// A stored stuck pattern (migration 0006): its detector id, the utterance ids it is made of in transcript order, and
/// who spoke in it, in order of first act. No text is stored.
/// </summary>
internal sealed record StoredPattern(string Detector, IReadOnlyList<string> Utterances, IReadOnlyList<Guid> People);
