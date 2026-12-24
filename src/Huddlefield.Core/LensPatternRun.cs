namespace Huddlefield.Core;

/// <summary>One completed lens run in a stored session, with the patterns its detectors found (migration 0006).</summary>
/// <param name="LensId">The lens.</param>
/// <param name="LensVersion">Its version when it ran.</param>
/// <param name="Model">The model that answered (the requested one when none was recorded).</param>
/// <param name="Complete">True when every pattern found is stored, false when some were left out or deleted, null when
/// the run never looked for patterns (no detectors, or stored before migration 0006).</param>
/// <param name="Patterns">The stored patterns.</param>
/// <param name="RequestedModel">The model the run asked for; null when unknown.</param>
public sealed record LensPatternRun(string LensId, int LensVersion, string Model, bool? Complete, IReadOnlyList<PatternPeople> Patterns, string? RequestedModel = null) : ILensRun;
