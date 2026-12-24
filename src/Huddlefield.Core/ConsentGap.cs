namespace Huddlefield.Core;

/// <summary>
/// A participant whose consent doesn't cover something the run needs.
/// </summary>
/// <param name="Participant">Who.</param>
/// <param name="Reason">Why, for the coach, e.g. "no consent recorded" or "withdrew on 2026-10-20".</param>
public sealed record ConsentGap(Participant Participant, string Reason);
