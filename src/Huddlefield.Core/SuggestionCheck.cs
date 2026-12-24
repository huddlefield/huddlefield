namespace Huddlefield.Core;

/// <summary>
/// The look-back (ADR 0012, M5 Step 6): evaluates a stored suggestion's success check in code, never by a model, on the
/// first stored session after the one it was made in where the check can be evaluated like for like.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The baseline is the check's measure in the suggestion's own session, read again from the stored data.</item>
/// <item>The check session is the first later stored session (history order) where the measure has a value. For a lens
/// code, that means a run with the same lens version and model as the baseline's run and at least the trigger's minimum
/// acts. For a pattern, it means a run of the baseline's lens, version and model with its full count (patterns complete
/// and none left out by consent), because a lower bound can't show a decrease.</item>
/// <item>A pattern baseline may be a lower bound (the matcher also matches on one): then improved still needs the
/// target, and worse is decided only where the bound proves it.</item>
/// <item>A group suggestion is checked on the lens its pattern was counted from when it matched
/// (<see cref="SuggestionToCheck.PatternLenses"/>); while that lens isn't loaded, nothing is decided. A suggestion
/// stored before migration 0009 has no counted lens, so each lens that looked for the pattern in the baseline session
/// is tried in id order; the first one with a check session decides.</item>
/// <item>Improved: the target is met (inclusive). Worse: strictly further the wrong way than the baseline. Unchanged:
/// anything else.</item>
/// <item>Closed: the entry is gone or at another version (the check comes from the entry version), or no later session
/// can ever be compared, because the loaded lens (what later default runs use) has another version or default model than
/// the baseline's run.</item>
/// <item>Otherwise the check stays open.</item>
/// <item>Consent (rule 5), as in <see cref="PlaybookMatcher"/>: a person check reads the target's trend only while they
/// grant <c>suggestions_about_me</c> and <c>role_profile</c>, and a pattern counts only when all its people grant
/// <c>group</c>. When consent or deleted data leaves the baseline without a value, nothing is decided and the status
/// is left as it is. A changed entry closes the suggestion whatever the consent, since that reads no data.</item>
/// </list>
/// The same data always gives the same outcome, so callers can evaluate again on every run and store only changes.
/// </remarks>
public static class SuggestionCheck
{
    /// <param name="suggestion">The stored suggestion.</param>
    /// <param name="entry">The loaded playbook entry with the suggestion's entry id; null when there is none.</param>
    /// <param name="lenses">Every loaded lens, to know which lenses find a pattern.</param>
    /// <param name="target">The target's stored sessions, oldest first; empty for a group suggestion or without consent.</param>
    /// <param name="group">Every stored session of the team, oldest first.</param>
    /// <param name="consents">Person id → the scopes of their current consent; absent means none.</param>
    /// <returns>The outcome, or null when the status must be left as it is.</returns>
    public static CheckOutcome? Evaluate(
        SuggestionToCheck suggestion,
        PlaybookEntry? entry,
        IReadOnlyCollection<LensDefinition> lenses,
        IReadOnlyList<PersonSessionHistory> target,
        IReadOnlyList<GroupSessionHistory> group,
        IReadOnlyDictionary<Guid, IReadOnlySet<ConsentScope>> consents)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        ArgumentNullException.ThrowIfNull(lenses);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(consents);

        if (entry is null || entry.Version != suggestion.EntryVersion || (entry.Trigger.Person is null) != (suggestion.PersonId is null))
        {
            return Closed;
        }

        var check = entry.SuccessCheck;
        if (suggestion.PersonId is { } person)
        {
            return SuggestionConsent.AllowsAboutPerson(consents.GetValueOrDefault(person))
                ? Person(check, entry.Trigger.Person!, lenses, suggestion.SessionId, target)
                : null;
        }

        return Group(check, lenses, suggestion.SessionId, group,
            p => consents.TryGetValue(p, out var scopes) && scopes.Contains(ConsentScope.Group),
            CountedLens(entry.Trigger.Group!, check.Pattern!, suggestion.PatternLenses));
    }

    // The lens the check's pattern condition was counted from (the loader makes the check one of the trigger's
    // conditions, each detector at most once, so the first match is the only one); null when none was stored, or the stored list doesn't fit the trigger, so the id-order fallback applies.
    private static string? CountedLens(GroupConditions conditions, string pattern, IReadOnlyList<string>? patternLenses)
    {
        if (patternLenses is null || patternLenses.Count != conditions.Patterns.Count)
        {
            return null;
        }

        for (var i = 0; i < conditions.Patterns.Count; i++)
        {
            if (conditions.Patterns[i].Detector == pattern)
            {
                return patternLenses[i];
            }
        }

        return null;
    }

    private static readonly CheckOutcome Closed = new(SuggestionStatus.Closed, null, null, null, null);

    private static CheckOutcome? Person(
        SuccessCheck check, PersonConditions conditions, IReadOnlyCollection<LensDefinition> lenses, Guid baselineSession, IReadOnlyList<PersonSessionHistory> sessions)
    {
        var index = IndexOf(sessions, s => s.SessionId == baselineSession);
        if (index < 0)
        {
            return null;
        }

        if (check.Metric is { } metric)
        {
            double? Measure(PersonSessionHistory s) => ConditionValues.Metric(metric, s);
            return Measure(sessions[index]) is { } value
                ? Compare(check, sessions, index, value, atLeast: false, Measure, s => (s.SessionId, s.HeldOn), incomparable: false)
                : null;
        }

        // The loader makes a lens-code check one of the trigger's own conditions; without one nothing can be decided.
        var baseline = sessions[index].Lenses.FirstOrDefault(l => l.LensId == check.Lens);
        if (conditions.LensCodes.FirstOrDefault(c => c.Lens == check.Lens && c.Code == check.Code) is not { } condition || baseline is null)
        {
            return null;
        }

        double? Share(PersonSessionHistory s) => ConditionValues.CodeShare(ComparableRuns.In(s.Lenses, baseline), check.Code!, condition.MinActs);
        return Share(sessions[index]) is { } share
            ? Compare(check, sessions, index, share, atLeast: false, Share, s => (s.SessionId, s.HeldOn),
                Moved(lenses, baseline))
            : null;
    }

    private static CheckOutcome? Group(
        SuccessCheck check, IReadOnlyCollection<LensDefinition> lenses, Guid baselineSession, IReadOnlyList<GroupSessionHistory> sessions,
        Func<Guid, bool> counted, string? countedLens)
    {
        var index = IndexOf(sessions, s => s.SessionId == baselineSession);
        if (index < 0)
        {
            return null;
        }

        var detector = check.Pattern!;
        var finders = ConditionValues.Finders(detector, lenses);
        if (countedLens is not null)
        {
            // Only the counted lens: another lens that saw the same stretch counted something else (M6 close C11).
            // Kept while it is loaded, even at a version that no longer lists the detector, so Moved can close the
            // suggestion; not loaded, it decides nothing, like any lens that isn't loaded.
            finders = lenses.Any(l => l.Id == countedLens) ? [countedLens] : [];
        }

        CheckOutcome? pending = null;
        foreach (var lens in finders)
        {
            if (sessions[index].Lenses.FirstOrDefault(l => l.LensId == lens) is not { Complete: not null } baseline)
            {
                continue;
            }

            // Only this lens's later runs at the baseline's version and model, with a full count, are compared with it.
            var (kept, exact) = ConditionValues.PatternCount(detector, baseline, counted);
            var outcome = Compare(check, sessions, index, kept, atLeast: !exact,
                s => ComparableRuns.In(s.Lenses, baseline) is { } run && ConditionValues.PatternCount(detector, run, counted) is (var value, true)
                    ? value
                    : null,
                s => (s.SessionId, s.HeldOn), Moved(lenses, baseline));
            if (outcome.CheckSessionId is not null)
            {
                return outcome;
            }

            // Open while any lens can still be compared; closed only when none can.
            if (pending is null || (pending.Status != SuggestionStatus.Open && outcome.Status == SuggestionStatus.Open))
            {
                pending = outcome;
            }
        }

        return pending;
    }

    // True when the loaded lens, which every later default run uses, has another version or model than the baseline's
    // run: no later session can match it. A one-off run on another model (`--model`) closes nothing, and a lens that
    // isn't loaded (removed, or skipped as broken) decides nothing (M5 close).
    private static bool Moved(IReadOnlyCollection<LensDefinition> lenses, ILensRun baseline) =>
        lenses.FirstOrDefault(l => l.Id == baseline.LensId) is { } lens
        && (lens.Version != baseline.LensVersion || !string.Equals(lens.Model, baseline.RequestedModel ?? baseline.Model, StringComparison.Ordinal));

    private static CheckOutcome Compare<T>(
        SuccessCheck check, IReadOnlyList<T> sessions, int index, double baseline, bool atLeast, Func<T, double?> measure,
        Func<T, (Guid Id, DateOnly HeldOn)> id, bool incomparable)
    {
        for (var i = index + 1; i < sessions.Count; i++)
        {
            if (measure(sessions[i]) is { } value)
            {
                var (session, heldOn) = id(sessions[i]);
                return new CheckOutcome(Outcome(check, baseline, atLeast, value), session, heldOn, baseline, value, atLeast);
            }
        }

        return new CheckOutcome(incomparable ? SuggestionStatus.Closed : SuggestionStatus.Open, null, null, baseline, null, atLeast);
    }

    // With a lower-bound baseline the true baseline may be higher, so only "below it" is proven: worse for an increase
    // check, never for a decrease check.
    private static SuggestionStatus Outcome(SuccessCheck check, double baseline, bool atLeast, double value) => check.Direction == CheckDirection.Increase
        ? value >= check.Target ? SuggestionStatus.Improved : value < baseline ? SuggestionStatus.Worse : SuggestionStatus.Unchanged
        : value <= check.Target ? SuggestionStatus.Improved : !atLeast && value > baseline ? SuggestionStatus.Worse : SuggestionStatus.Unchanged;

    private static int IndexOf<T>(IReadOnlyList<T> items, Func<T, bool> match)
    {
        for (var i = 0; i < items.Count; i++)
        {
            if (match(items[i]))
            {
                return i;
            }
        }

        return -1;
    }
}
