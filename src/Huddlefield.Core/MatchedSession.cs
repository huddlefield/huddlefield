namespace Huddlefield.Core;

/// <summary>One session in which every condition of a trigger held.</summary>
/// <param name="SessionId">The stored session.</param>
/// <param name="HeldOn">When the meeting took place.</param>
/// <param name="Values">Each condition's value in this session, in trigger order (metrics, then lens code shares; or
/// pattern counts).</param>
public sealed record MatchedSession(Guid SessionId, DateOnly HeldOn, IReadOnlyList<double> Values);
