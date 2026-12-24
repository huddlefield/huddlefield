namespace Huddlefield.Core;

/// <summary>One stored session of a team, as group triggers see it (M5 Step 4).</summary>
/// <param name="SessionId">The stored session.</param>
/// <param name="HeldOn">When the meeting took place; histories are ordered by it.</param>
/// <param name="Lenses">The completed lens runs in the session.</param>
public sealed record GroupSessionHistory(Guid SessionId, DateOnly HeldOn, IReadOnlyList<LensPatternRun> Lenses);
