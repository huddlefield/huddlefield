using Huddlefield.Core;
using Huddlefield.Store;

namespace Huddlefield.Cli;

/// <summary>A stored suggestion after this run's look-back (M5 Step 6), for the report's Suggestions section (Step 7).</summary>
/// <param name="Suggestion">The stored suggestion, with its status before this run.</param>
/// <param name="Outcome">This run's evaluation; null when the status was left as it is.</param>
/// <param name="Changed">Whether this run stored a new status (<paramref name="Outcome"/>'s).</param>
internal sealed record CheckedSuggestion(StoredSuggestion Suggestion, CheckOutcome? Outcome, bool Changed)
{
    /// <summary>The status after this run.</summary>
    public SuggestionStatus Status => Changed ? Outcome!.Status : Suggestion.Status;
}
