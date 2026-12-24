namespace Huddlefield.Core;

/// <summary>A stored stuck pattern as a group trigger sees it: its detector and who spoke in it, no utterances.</summary>
/// <param name="Detector">The detector id, e.g. action-modes.untested_agreement.</param>
/// <param name="People">The people who spoke in it, in order of first act.</param>
public sealed record PatternPeople(string Detector, IReadOnlyList<Guid> People);
