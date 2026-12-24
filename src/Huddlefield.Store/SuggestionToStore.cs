namespace Huddlefield.Store;

/// <summary>
/// A completed, checked remedy selection to store (migration 0007, ADR 0012): ids, versions and models only, never the
/// explanation.
/// </summary>
/// <param name="SessionId">The stored meeting it was chosen for.</param>
/// <param name="PersonId">The person the entry is about; null for a group entry.</param>
/// <param name="EntryId">The playbook entry.</param>
/// <param name="EntryVersion">The entry's version, which says which success check applies.</param>
/// <param name="RemedyIds">The chosen remedy ids.</param>
/// <param name="Evidence">The cited utterance ids.</param>
/// <param name="SelectionVersion">The selection prompt's version.</param>
/// <param name="Model">The model asked.</param>
/// <param name="AnsweredModel">The model that answered, when the API said.</param>
/// <param name="People">Everyone it names: the target person and the speakers of the cited lines.</param>
/// <param name="PatternLenses">For a group entry, the lens each pattern condition was counted from
/// (<c>PlaybookMatch.PatternLenses</c>), so the look-back checks that lens (migration 0009); null for a person entry.</param>
public sealed record SuggestionToStore(
    Guid SessionId,
    Guid? PersonId,
    string EntryId,
    int EntryVersion,
    IReadOnlyList<string> RemedyIds,
    IReadOnlyList<string> Evidence,
    int SelectionVersion,
    string Model,
    string? AnsweredModel,
    IReadOnlyList<Guid> People,
    IReadOnlyList<string>? PatternLenses = null);
