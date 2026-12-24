namespace Huddlefield.Core;

/// <summary>
/// The consent a suggestion about a person needs (rule 5, ADR 0012): it reads their trend, so <c>role_profile</c>, and is
/// about them, so <c>suggestions_about_me</c>. Matching, storing and checking suggestions all ask this one rule.
/// </summary>
public static class SuggestionConsent
{
    /// <param name="scopes">The person's current consent scopes; null when they have none.</param>
    public static bool AllowsAboutPerson(IReadOnlySet<ConsentScope>? scopes) =>
        scopes is not null && scopes.Contains(ConsentScope.SuggestionsAboutMe) && scopes.Contains(ConsentScope.RoleProfile);
}
