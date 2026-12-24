namespace Huddlefield.Core;

/// <summary>
/// When a playbook entry applies, written only in terms code already computes (ADR 0012). Exactly one of
/// <paramref name="Person"/> and <paramref name="Group"/> is set, and it is the entry's scope: a person entry needs that
/// person's <c>suggestions_about_me</c> consent, a group entry <c>group</c> consent from everyone it counts.
/// </summary>
/// <param name="Sessions">Every condition must hold in each of the latest this-many sessions in which all of them can
/// be evaluated. A session where one can't (no timing, a named lens not run at its latest version and model, patterns
/// never looked for) is skipped and doesn't break the run, as TrendRules skips uncoded sessions.</param>
/// <param name="Person">Conditions on one person's numbers, or null.</param>
/// <param name="Group">Conditions on the session's detected patterns, or null.</param>
public sealed record PlaybookTrigger(int Sessions, PersonConditions? Person, GroupConditions? Group);
