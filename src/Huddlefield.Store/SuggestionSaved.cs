namespace Huddlefield.Store;

/// <summary>What <see cref="SuggestionStore.SaveAsync"/> did with a suggestion.</summary>
public enum SuggestionSaved
{
    /// <summary>It was stored, replacing this meeting's open suggestion for the same entry and subject.</summary>
    Stored,

    /// <summary>
    /// Not stored: since the run started, the target no longer grants <c>suggestions_about_me</c> and <c>role_profile</c>,
    /// or someone it names withdrew.
    /// </summary>
    ConsentChanged,

    /// <summary>Not stored: this meeting's suggestion for the same entry and subject has already been checked.</summary>
    AlreadyChecked,
}
