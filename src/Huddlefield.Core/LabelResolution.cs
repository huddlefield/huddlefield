namespace Huddlefield.Core;

/// <summary>
/// What identity resolution found for one speaker label.
/// </summary>
/// <param name="Participant">The session participant whose label was checked.</param>
/// <param name="Match">The person an exact alias links it to, or null.</param>
/// <param name="Suggestions">Close matches the coach may confirm, in pseudonym order; empty when linked.</param>
public sealed record LabelResolution(Participant Participant, Person? Match, IReadOnlyList<Person> Suggestions);
