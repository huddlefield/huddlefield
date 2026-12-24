namespace Huddlefield.Core;

/// <summary>A stored suggestion as the look-back sees it (M5 Step 6): ids only.</summary>
/// <param name="SessionId">The session it was made in: the baseline.</param>
/// <param name="PersonId">The person a person entry is about; null for a group entry.</param>
/// <param name="EntryId">The playbook entry it came from.</param>
/// <param name="EntryVersion">That entry's version then; the check comes from this version.</param>
/// <param name="PatternLenses">For a group entry, the lens each pattern condition was counted from when it matched, in
/// trigger order (migration 0009); null for a person entry and a suggestion stored before 0009.</param>
public sealed record SuggestionToCheck(
    Guid SessionId, Guid? PersonId, string EntryId, int EntryVersion, IReadOnlyList<string>? PatternLenses = null);
