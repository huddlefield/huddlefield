using Huddlefield.Core;

namespace Huddlefield.Reports;

/// <summary>An earlier suggestion's check, as the coach-only "Suggestions" section shows it (M5 Step 7).</summary>
/// <param name="EntryId">The playbook entry it came from.</param>
/// <param name="Subject">The person's name, or "team" for a group entry.</param>
/// <param name="SuggestedOn">The meeting date of the session it was made in.</param>
/// <param name="Status">Its status after this run's look-back.</param>
/// <param name="Outcome">This run's evaluation, or null when the status was left as it is.</param>
/// <param name="Target">The success check's target, or null when the entry is gone.</param>
public sealed record CheckShown(string EntryId, string Subject, DateOnly SuggestedOn, SuggestionStatus Status, CheckOutcome? Outcome, double? Target);
