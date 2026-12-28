namespace Huddlefield.Core;

/// <summary>
/// The snake_case names of <see cref="ConsentScope"/> and <see cref="ConsentMethod"/>, as lens.json, the store and
/// the CLI write them.
/// </summary>
public static class ConsentNames
{
    private static readonly Dictionary<ConsentScope, string> Scopes = new()
    {
        [ConsentScope.Group] = "group",
        [ConsentScope.RoleProfile] = "role_profile",
        [ConsentScope.Pairs] = "pairs",
        [ConsentScope.SuggestionsAboutMe] = "suggestions_about_me",
        [ConsentScope.TranscriptRetention] = "transcript_retention",
        [ConsentScope.ShareTotals] = "share_totals",
    };

    private static readonly Dictionary<ConsentMethod, string> Methods = new()
    {
        [ConsentMethod.SignedForm] = "signed_form",
        [ConsentMethod.Verbal] = "verbal",
        [ConsentMethod.Withdrawal] = "withdrawal",
        [ConsentMethod.CoachAttested] = "coach_attested",
    };

    /// <summary>Every scope name, in <see cref="ConsentScope"/> order.</summary>
    public static IReadOnlyList<string> AllScopes { get; } = [.. Enum.GetValues<ConsentScope>().Select(Of)];

    public static string Of(ConsentScope scope) => Scopes[scope];

    public static string Of(ConsentMethod method) => Methods[method];

    /// <summary>Parses a scope name, ignoring case and surrounding space.</summary>
    public static bool TryParseScope(string name, out ConsentScope scope) => TryParse(Scopes, name, out scope);

    /// <summary>Parses a method name, ignoring case and surrounding space.</summary>
    public static bool TryParseMethod(string name, out ConsentMethod method) => TryParse(Methods, name, out method);

    private static bool TryParse<T>(Dictionary<T, string> names, string name, out T value)
        where T : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(name);
        foreach (var (key, text) in names)
        {
            if (string.Equals(text, name.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                value = key;
                return true;
            }
        }

        value = default;
        return false;
    }
}
