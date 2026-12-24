namespace Huddlefield.Core;

/// <summary>
/// What the next session is measured on (ADR 0012): one measure, a direction and a target. Exactly one measure is set,
/// and the loader makes it one of the trigger's own conditions: a metric or a lens code for a person entry, a pattern
/// count for a group entry. The direction points away from that condition and the target lies strictly past its
/// threshold, so a session that meets the check can't meet the condition.
/// </summary>
/// <remarks>
/// The look-back (Step 6) evaluates the check only on a session where its condition is evaluable, with that
/// condition's minimum coded acts, so it compares like with like; otherwise the check stays open. A pattern count is a
/// lower bound unless the session's patterns are complete (<c>patterns_complete = 1</c>), so a pattern check counts
/// only on such a session: a partial count of 0 can't show a decrease.
/// </remarks>
/// <param name="Metric">A person's turn-taking number, or null.</param>
/// <param name="Lens">With <paramref name="Code"/>, the share of a person's coded acts that carry the code, or null.</param>
/// <param name="Code">The code, set exactly when <paramref name="Lens"/> is.</param>
/// <param name="Pattern">A detector id whose count per session is measured, or null.</param>
/// <param name="Direction">Which way is better.</param>
/// <param name="Target">Met when the measure reaches it (inclusive) in <paramref name="Direction"/>.</param>
public sealed record SuccessCheck(TriggerMetric? Metric, string? Lens, string? Code, string? Pattern, CheckDirection Direction, double Target);
