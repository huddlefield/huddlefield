namespace Huddlefield.Core;

/// <summary>
/// A kind of analysis a person can agree to, each yes or no (architecture.md, Consent). Names in files and the
/// store are snake_case (<see cref="ConsentNames"/>), the same strings as <c>consent_scope</c> in lens.json.
/// </summary>
public enum ConsentScope
{
    /// <summary>Counted in group-level patterns and metrics.</summary>
    Group,

    /// <summary>Their own role profile (e.g. action-modes) and its trend.</summary>
    RoleProfile,

    /// <summary>Pair analysis with other participants.</summary>
    Pairs,

    /// <summary>Suggestions that name them specifically.</summary>
    SuggestionsAboutMe,

    /// <summary>Their words kept for the retention window rather than deleted after analysis.</summary>
    TranscriptRetention,

    /// <summary>Their meetings included in team averages the coach gives to others, such as management (ADR 0020).</summary>
    ShareTotals,
}
