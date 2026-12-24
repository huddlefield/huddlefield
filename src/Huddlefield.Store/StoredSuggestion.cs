using Huddlefield.Core;

namespace Huddlefield.Store;

/// <summary>A stored suggestion as the look-back reads it (M5 Step 6): ids, versions and a status, no text.</summary>
/// <param name="Id">The suggestion.</param>
/// <param name="HeldOn">The meeting date of the session it was made in.</param>
/// <param name="Check">What <see cref="SuggestionCheck"/> needs.</param>
/// <param name="Status">Its stored status.</param>
public sealed record StoredSuggestion(Guid Id, DateOnly HeldOn, SuggestionToCheck Check, SuggestionStatus Status);
