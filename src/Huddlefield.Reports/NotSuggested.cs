namespace Huddlefield.Reports;

/// <summary>A playbook match with no suggestion this run, and why (M5 Step 7).</summary>
/// <param name="EntryId">The matched playbook entry.</param>
/// <param name="Subject">The person's name, or "team" for a group entry.</param>
/// <param name="Reason">Why there is no suggestion, e.g. "run analyze with --suggest to pick remedies (paid)".</param>
public sealed record NotSuggested(string EntryId, string Subject, string Reason);
