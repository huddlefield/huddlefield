namespace Huddlefield.Core;

/// <summary>
/// The code side of remedy selection (ADR 0012, M5 Step 5): builds the bounded, pseudonymized input for one playbook
/// match, and holds the answer to it (rules 3 and 4). Pure: no I/O, no model.
/// </summary>
/// <remarks>
/// Only the meeting just analysed gives lines: earlier transcripts aren't stored, and a match always includes it. The
/// lines come from what triggered the entry: a person's own utterances for a metric, their findings with the code for a
/// lens-code condition, the detected patterns for a group entry. Findings' rationale is never sent: it is model prose
/// and, once re-identified, holds names. Of the earlier sessions only their count is sent, never their numbers (rule 2:
/// no raw metrics history).
/// Consent (rule 5): the subject of a person entry granted <c>suggestions_about_me</c> and <c>role_profile</c> (the
/// matcher checks). Anyone else's words are sent only when a lens completed in this run, because then everyone in the
/// meeting granted that lens's scope and the whole redacted meeting already went to a model; <c>group</c> alone covers
/// counts, not words. So without a lens, a metric entry sends the subject's lines only, without the line before.
/// </remarks>
public static class RemedySelection
{
    /// <summary>Selection calls per run, in match order (ADR 0012: one or two suggestions per session).</summary>
    public const int MaxPerRun = 2;

    /// <summary>A person's own utterances sent for a metric condition, evenly spaced over the meeting.</summary>
    public const int MaxSpeakerLines = 20;

    /// <summary>A person's findings sent per lens-code condition, in transcript order.</summary>
    public const int MaxCodeFindings = 10;

    /// <summary>Patterns sent per pattern condition.</summary>
    public const int MaxPatterns = 3;

    /// <summary>Utterances sent per pattern: a pattern can run for many acts.</summary>
    public const int MaxLinesPerPattern = 6;

    /// <summary>Remedies an answer may pick.</summary>
    public const int MaxRemedies = 2;

    /// <summary>
    /// The input for one match.
    /// </summary>
    /// <param name="match">The matched entry.</param>
    /// <param name="currentSession">The stored id of the meeting just analysed, one of the match's sessions.</param>
    /// <param name="subjectParticipantId">The participant a person entry is about; null for a group entry.</param>
    /// <param name="session">The redacted session the lenses ran on.</param>
    /// <param name="reidentifier">Maps pseudonyms to participant ids, to read the re-identified results; nothing from it
    /// is put in the input.</param>
    /// <param name="completed">This run's completed lenses with their checked, re-identified results; when there are none,
    /// only the subject's own words are sent.</param>
    /// <param name="grantsGroup">Whether a participant id's person currently grants <c>group</c>: a group entry cites only
    /// patterns whose people all do, as <see cref="PlaybookMatcher"/> counts them (rule 5). Patterns come only
    /// from the lens the matcher counted them from (<see cref="PlaybookMatch.PatternLenses"/>).</param>
    /// <exception cref="ArgumentException">The subject is missing for a person entry, given for a group entry, or not in
    /// the session; or a group match doesn't name a counted lens per pattern condition.</exception>
    public static SelectionInput BuildInput(
        PlaybookMatch match, Guid currentSession, string? subjectParticipantId, RedactedSession session, IReidentifier reidentifier,
        IReadOnlyList<(LensDefinition Lens, LensResult Result)> completed, Func<string, bool> grantsGroup)
    {
        ArgumentNullException.ThrowIfNull(match);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(reidentifier);
        ArgumentNullException.ThrowIfNull(completed);
        ArgumentNullException.ThrowIfNull(grantsGroup);

        var entry = match.Entry;
        var trigger = entry.Trigger;
        if ((trigger.Person is null) != (subjectParticipantId is null))
        {
            throw new ArgumentException("A person entry needs its subject and a group entry has none.", nameof(subjectParticipantId));
        }

        var pseudonymOf = session.Participants
            .Select(p => (p.Pseudonym, Id: reidentifier.ParticipantId(p.Pseudonym)))
            .Where(p => p.Id is not null)
            .ToDictionary(p => p.Id!, p => p.Pseudonym, StringComparer.Ordinal);
        string? subject = null;
        if (subjectParticipantId is not null && !pseudonymOf.TryGetValue(subjectParticipantId, out subject))
        {
            throw new ArgumentException($"Participant {subjectParticipantId} is not in the session.", nameof(subjectParticipantId));
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var conditions = Conditions(trigger);
        if (trigger.Person is { } person)
        {
            var withContext = completed.Count > 0;
            if (person.Metrics.Count > 0)
            {
                ids.UnionWith(SpeakerLines(session, subject!, withContext));
            }

            foreach (var condition in person.LensCodes)
            {
                ids.UnionWith(CodeLines(condition, subjectParticipantId!, completed));
            }

            // A share "at most" can hold with no finding of the code at all; the person's own lines still show the meeting.
            if (ids.Count == 0)
            {
                ids.UnionWith(SpeakerLines(session, subject!, withContext));
            }
        }
        else
        {
            var group = trigger.Group!;
            // PlaybookMatch checked one counted lens per condition when it was made (and on `with`).
            foreach (var (condition, finder) in group.Patterns.Zip(match.PatternLenses!))
            {
                // Only the lens PlaybookMatcher counted this meeting's patterns from, and only patterns it counted (people
                // who all grant group; none is counted for nobody): another lens that saw the same stretch would cite
                // patterns that were never counted.
                ids.UnionWith(completed
                    .Where(c => c.Lens.Id == finder)
                    .SelectMany(c => c.Result.Patterns)
                    .Where(p => p.Detector == condition.Detector && p.Participants.Count > 0 && p.Participants.All(grantsGroup))
                    .Take(MaxPatterns)
                    .SelectMany(p => p.Utterances.Take(MaxLinesPerPattern)));
            }
        }

        var lines = session.Utterances.Where(u => ids.Contains(u.Id)).Select(u => new SelectionLine(u.Id, u.Pseudonym, u.Text)).ToList();
        return new SelectionInput(
            new SelectionEntry(entry.Id, entry.Name, entry.Description, entry.Framework),
            entry.Remedies,
            subject,
            session.Participants,
            conditions,
            match.Sessions.Count,
            [.. match.Sessions.Single(s => s.SessionId == currentSession).Values.Select(v => Math.Round(v, 3))],
            lines);
    }

    /// <summary>
    /// A trigger's conditions as the selection call states them, in trigger order: a person entry's metrics, then its
    /// lens codes; a group entry's patterns.
    /// </summary>
    public static IReadOnlyList<SelectionCondition> Conditions(PlaybookTrigger trigger)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        return trigger.Person is { } person
            ?
            [
                .. person.Metrics.Select(c => new SelectionCondition(MetricName(c.Metric), c.Op, c.Value)),
                .. person.LensCodes.Select(c => new SelectionCondition($"{c.Lens}.{c.Code} share of coded acts", c.Op, c.Share)),
            ]
            : [.. trigger.Group!.Patterns.Select(c => new SelectionCondition($"{c.Detector} patterns in the meeting", ConditionOp.AtLeast, c.MinCount))];
    }

    /// <summary>
    /// Keeps an answer code can stand behind (ADR 0012); any other answer is dropped whole and comes back inconclusive.
    /// It must pick one or two distinct remedy ids of the entry, cite at least one id and only ids the input sent, name
    /// only pseudonyms of the meeting or ones mentioned in a cited line (a workspace person who wasn't there is talked
    /// about, as in <see cref="Synthesis"/>), and pass the wording check (rule 4).
    /// </summary>
    public static SelectionResult KeepSupported(SelectionResult result, SelectionInput input)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(input);
        if (result.Status != LensStatus.Completed)
        {
            return result;
        }

        var remedies = input.Remedies.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var citable = input.CitableIds;
        var people = input.People.Select(p => p.Pseudonym)
            .Concat(input.Evidence.Where(l => result.Evidence.Contains(l.Id, StringComparer.Ordinal)).SelectMany(l => PseudonymText.In(l.Text)))
            .ToHashSet(StringComparer.Ordinal);
        var problem =
            result.RemedyIds.Count is 0 or > MaxRemedies ? $"it picked {result.RemedyIds.Count} remedies, not one or two"
            : result.RemedyIds.Distinct(StringComparer.Ordinal).Count() != result.RemedyIds.Count ? "it picked a remedy twice"
            : result.RemedyIds.FirstOrDefault(id => !remedies.Contains(id)) is { } unknown ? $"remedy '{unknown}' is not in the entry"
            : result.Evidence.Count == 0 ? "it cited no evidence"
            : result.Evidence.FirstOrDefault(id => !citable.Contains(id)) is { } uncited ? $"evidence '{uncited}' was not sent"
            : PseudonymText.In(result.Explanation).FirstOrDefault(m => !people.Contains(m)) is { } stranger
                ? $"the explanation names {stranger}, who is neither in the meeting nor in a cited line"
            : FindingWording.FirstDisallowed(result.Explanation) is { } word ? $"the explanation uses the word '{word}'"
            : null;
        return problem is null
            ? result
            : result with { Status = LensStatus.Inconclusive, RemedyIds = [], Explanation = "", Evidence = [], Reason = $"The answer was dropped: {problem}." };
    }

    /// <summary>
    /// The pseudonyms that spoke the lines a kept answer cites, in line order: with the subject, the people a stored
    /// suggestion names, so a withdrawal deletes it (M5 Step 5b).
    /// </summary>
    public static IReadOnlyList<string> CitedSpeakers(SelectionInput input, SelectionResult result)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(result);
        var cited = result.Evidence.ToHashSet(StringComparer.Ordinal);
        return [.. input.Evidence.Where(l => cited.Contains(l.Id)).Select(l => l.Speaker).Distinct(StringComparer.Ordinal)];
    }

    // The person's own utterances, evenly spaced; with context, each with the line before it so a reply is read in context.
    private static IEnumerable<string> SpeakerLines(RedactedSession session, string pseudonym, bool withContext)
    {
        var utterances = session.Utterances;
        var own = utterances.Select((u, i) => (u, i)).Where(x => x.u.Pseudonym == pseudonym).Select(x => x.i).ToList();
        var picked = own.Count <= MaxSpeakerLines
            ? own
            : [.. Enumerable.Range(0, MaxSpeakerLines).Select(k => own[(int)((long)k * own.Count / MaxSpeakerLines)])];
        return picked.SelectMany(i => withContext && i > 0 ? new[] { utterances[i - 1].Id, utterances[i].Id } : [utterances[i].Id]);
    }

    // The evidence of the person's findings with the code, credited as the matcher counts them (a reply only for its replier).
    private static IEnumerable<string> CodeLines(
        LensCodeCondition condition, string participantId, IReadOnlyList<(LensDefinition Lens, LensResult Result)> completed) =>
        completed
            .Where(c => c.Lens.Id == condition.Lens)
            .SelectMany(c => FindingCredit.Of(c.Lens.Shape, c.Result.Findings).Zip(c.Result.Findings))
            .Where(x => x.First.Code == condition.Code && x.First.Participants.Contains(participantId, StringComparer.Ordinal))
            .Take(MaxCodeFindings)
            .SelectMany(x => x.Second.Evidence);

    private static string MetricName(TriggerMetric metric) => metric == TriggerMetric.SpeakingShareVsEven
        ? $"{TriggerMetricNames.Of(metric)} (speaking share divided by an even share; 1 is even)"
        : TriggerMetricNames.Of(metric);
}
