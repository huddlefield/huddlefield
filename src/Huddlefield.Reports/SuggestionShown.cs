using Huddlefield.Core;

namespace Huddlefield.Reports;

/// <summary>
/// A suggestion kept this run, as the coach-only "Suggestions" section shows it (M5 Step 7). The explanation exists only
/// in this run (it is never stored).
/// </summary>
/// <param name="Entry">The playbook entry it came from: its name, remedies and success check.</param>
/// <param name="Subject">The person's name, or "team" for a group entry.</param>
/// <param name="RemedyIds">The chosen remedies, ids of <paramref name="Entry"/>'s remedies.</param>
/// <param name="Explanation">Why, with names restored.</param>
/// <param name="Evidence">The cited utterance ids of this session; shown as timestamps.</param>
public sealed record SuggestionShown(PlaybookEntry Entry, string Subject, IReadOnlyList<string> RemedyIds, string Explanation, IReadOnlyList<string> Evidence);
