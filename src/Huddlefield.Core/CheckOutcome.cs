namespace Huddlefield.Core;

/// <summary>What <see cref="SuggestionCheck"/> found for one suggestion.</summary>
/// <param name="Status">The status the suggestion should have now.</param>
/// <param name="CheckSessionId">The session it was checked on; null unless improved, unchanged or worse.</param>
/// <param name="CheckedOn">That session's meeting date.</param>
/// <param name="Baseline">The check's measure in the suggestion's own session, when known.</param>
/// <param name="Value">The measure in the check session.</param>
/// <param name="BaselineIsLowerBound">True when the baseline is a pattern count with some left out: the real one may be higher.</param>
public sealed record CheckOutcome(
    SuggestionStatus Status, Guid? CheckSessionId, DateOnly? CheckedOn, double? Baseline, double? Value, bool BaselineIsLowerBound = false);
