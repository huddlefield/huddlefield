namespace Huddlefield.Core;

/// <summary>
/// A playbook entry whose trigger held (ADR 0012), found by <see cref="PlaybookMatcher"/> in code. The remedy-selection
/// call (M5 Step 5) gets one of these per match.
/// </summary>
/// <param name="Entry">The entry.</param>
/// <param name="PersonId">The person a person entry is about; null for a group entry.</param>
/// <param name="Sessions">The sessions it held in, oldest first; the current session is always the last.</param>
/// <param name="PatternLenses">For a group entry, the lens each pattern condition was counted from in the current
/// session, in trigger order, so the selection cites only counted patterns; null for a person entry. A group match
/// without one lens per condition throws here, when it is made, not later inside a paid <c>analyze --suggest</c>.</param>
public sealed record PlaybookMatch(
    PlaybookEntry Entry, Guid? PersonId, IReadOnlyList<MatchedSession> Sessions, IReadOnlyList<string>? PatternLenses = null)
{
    private readonly PlaybookEntry entry = Entry;

    // Checked in Entry's init too: `with { Entry = … }` copies PatternLenses and would otherwise skip the check.
    public PlaybookEntry Entry
    {
        get => entry;
        init
        {
            Checked(value, PatternLenses);
            entry = value;
        }
    }

    // Get-only, so `with` can't set it past the check.
    public IReadOnlyList<string>? PatternLenses { get; } = Checked(Entry, PatternLenses);

    private static IReadOnlyList<string>? Checked(PlaybookEntry? entry, IReadOnlyList<string>? patternLenses) =>
        entry?.Trigger.Group is { } group && patternLenses?.Count != group.Patterns.Count
            ? throw new ArgumentException("A group match needs the lens each pattern condition was counted from.", nameof(patternLenses))
            : patternLenses;
}
