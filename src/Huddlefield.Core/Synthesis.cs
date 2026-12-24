
namespace Huddlefield.Core;

/// <summary>
/// The code side of the synthesis (ADR 0010): builds its bounded, pseudonymized input from validated lens results, and
/// checks its answer against that input (rules 3 and 4). Pure: no I/O, no model.
/// </summary>
public static class Synthesis
{
    /// <summary>Lenses that must complete before a summary is worth a call: one lens's section already says it all.</summary>
    public const int FewestLenses = 2;

    /// <summary>Example findings sent per lens, person and code; the counts are always sent in full.</summary>
    public const int MaxExamplesPerCode = 3;

    /// <summary>Patterns sent per detector; how many each found is always sent in full.</summary>
    public const int MaxPatternsPerDetector = 10;

    /// <summary>Patterns per detector whose acts go along as examples.</summary>
    public const int MaxPatternsWithExamples = 3;

    /// <summary>Acts of each such pattern that go along as examples: a pattern can run for many acts.</summary>
    public const int MaxExamplesPerPattern = 6;

    /// <summary>
    /// The input for the completed lenses: turn-taking numbers by pseudonym, each lens's counts per person and code,
    /// positions and reply pairs where the lens has them, every detected pattern, and examples (each pattern's coded
    /// findings, plus the first <see cref="MaxExamplesPerCode"/> per person and code). Results must still carry
    /// pseudonyms, before re-identification.
    /// </summary>
    /// <param name="session">The redacted session the lenses ran on.</param>
    /// <param name="turnTaking">Turn-taking numbers, by participant id.</param>
    /// <param name="reidentifier">Maps each pseudonym to its participant id, to pair it with its numbers; nothing from
    /// it is put in the input.</param>
    /// <param name="completed">Completed lenses with their checked, pseudonymized results, in request order.</param>
    /// <param name="notCompleted">The other requested lenses with their results; only id and status go into the input.</param>
    public static SynthesisInput BuildInput(
        RedactedSession session, TurnTakingResult turnTaking, IReidentifier reidentifier, IReadOnlyList<(LensDefinition Lens, LensResult Result)> completed,
        IReadOnlyList<(LensDefinition Lens, LensResult Result)> notCompleted)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(turnTaking);
        ArgumentNullException.ThrowIfNull(reidentifier);
        ArgumentNullException.ThrowIfNull(completed);
        ArgumentNullException.ThrowIfNull(notCompleted);

        var numbers = turnTaking.Participants.ToDictionary(p => p.ParticipantId, StringComparer.Ordinal);
        var people = session.Participants
            .Select(p => (Participant: p, Numbers: reidentifier.ParticipantId(p.Pseudonym) is { } id ? numbers.GetValueOrDefault(id) : null))
            .Select(p => new SynthesisPerson(
                p.Participant.Pseudonym, p.Participant.Role.ToString().ToLowerInvariant(), Share(p.Numbers?.SpeakingShare), p.Numbers?.Turns ?? 0,
                p.Numbers?.InterruptionsGiven ?? 0, p.Numbers?.InterruptionsReceived ?? 0, p.Numbers?.Questions ?? 0))
            .ToList();

        return new SynthesisInput(
            people,
            [.. completed.Select(c => Lens(c.Lens, c.Result))],
            [.. notCompleted.Select(n => new SynthesisNotCompleted(n.Lens.Id, n.Result.Status.ToString().ToLowerInvariant()))]);
    }

    /// <summary>Decimals a speaking share keeps: the report's one-decimal percent, so a quoted share matches it.</summary>
    private const int ShareDecimals = 3;

    // Unrounded, the model quoted "0.37723993483825935" (M8 Step 5). Rounded in decimal, away from zero, like the
    // report's "0.0" format: in double, 0.5005 would round to 0.5 while the report shows 50.1 %.
    private static double? Share(double? share) =>
        share is { } value ? (double)Math.Round((decimal)value, ShareDecimals, MidpointRounding.AwayFromZero) : null;

    // Per-person numbers go only for a lens whose consent covers a person's profile or pairs; otherwise the model gets the
    // totals alone, and no finding or pattern that names someone (rule 5).
    private static bool SendsPeople(LensDefinition lens) => lens.ConsentScope is ConsentScope.RoleProfile or ConsentScope.Pairs;

    private static SynthesisLens Lens(LensDefinition lens, LensResult result)
    {
        var findings = result.Findings;
        var totals = findings.GroupBy(f => f.Code, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var byDetector = result.Patterns.GroupBy(p => p.Detector, StringComparer.Ordinal).ToList();
        var patternCounts = byDetector.OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        if (!SendsPeople(lens))
        {
            return new SynthesisLens(lens.Id, lens.Framework, new Dictionary<string, IReadOnlyDictionary<string, int>>(), totals, [], [], patternCounts, [], []);
        }

        // An act counts for everyone it names, a reply for its replier only (FindingCredit).
        var credited = FindingCredit.Of(lens.Shape, findings);
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> codes = credited
            .SelectMany(f => f.Participants.Select(person => (Person: person, f.Code)))
            .GroupBy(x => x.Person, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyDictionary<string, int>)g.GroupBy(x => x.Code, StringComparer.Ordinal)
                    .OrderBy(c => c.Key, StringComparer.Ordinal)
                    .ToDictionary(c => c.Key, c => c.Count(), StringComparer.Ordinal),
                StringComparer.Ordinal);
        IReadOnlyList<SynthesisPosition> positions = lens.Views.Contains(LensView.PositionPlot)
            ? [.. InteractionField.Positions(credited).Values.OrderBy(p => p.Participant, StringComparer.Ordinal).Select(SynthesisPosition.From)]
            : [];
        // Pairs needs both participants of a reply, so it reads the findings as coded, not the credited ones.
        var replies = lens.Shape == FindingShape.Replies ? ReplyRelations.Pairs(findings) : [];

        // Bounded however long the meeting (ADR 0010): the first few patterns of each detector, with the counts in full;
        // the first few acts of the first patterns as examples, so the model can describe them; then the first few of each
        // person and code. Grouped, not in transcript order: the ids carry the order.
        var patterns = byDetector.SelectMany(g => g.Take(MaxPatternsPerDetector)).ToList();
        var inPatterns = byDetector.SelectMany(g => g.Take(MaxPatternsWithExamples))
            .SelectMany(p => p.Utterances.Take(MaxExamplesPerPattern))
            .ToHashSet(StringComparer.Ordinal);
        var examples = findings.Where(f => inPatterns.Contains(f.Evidence[0]))
            .Concat(credited.Zip(findings)
                .SelectMany(x => x.First.Participants.Select(person => (Person: person, x.First.Code, Finding: x.Second)))
                .GroupBy(x => (x.Person, x.Code)).SelectMany(g => g.Take(MaxExamplesPerCode).Select(x => x.Finding)))
            .Distinct()
            .ToList();

        return new SynthesisLens(lens.Id, lens.Framework, codes, totals, positions, replies, patternCounts, patterns, examples);
    }

    /// <summary>
    /// Keeps the observations code can stand behind (rules 3 and 4); the rest are dropped and counted. An observation
    /// must cite at least one id, and only ids the input sent. Everyone it names must be a session pseudonym and show up
    /// in what it cites: as a cited utterance's speaker, in a cited example finding, or in a cited pattern. Every
    /// pseudonym in its text must be one it names or one mentioned in a cited utterance. A pattern it names must be
    /// detected at one of the cited utterances, in a pattern the input sent (so it is also one of the detected ones).
    /// Its text must pass the wording check.
    /// </summary>
    public static SynthesisResult KeepSupported(SynthesisResult result, SynthesisInput input, RedactedSession session)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(session);
        var pseudonyms = session.Participants.Select(p => p.Pseudonym).ToHashSet(StringComparer.Ordinal);
        var speakers = session.Utterances.ToDictionary(u => u.Id, u => u.Pseudonym, StringComparer.Ordinal);
        var texts = session.Utterances.ToDictionary(u => u.Id, u => u.Text, StringComparer.Ordinal);
        var examples = input.Lenses.SelectMany(l => l.Examples).ToList();
        var patterns = input.Lenses.SelectMany(l => l.Patterns).ToList();

        bool Supported(SynthesisObservation o)
        {
            if (o.Evidence.Count == 0 || !o.Evidence.All(input.CitableIds.Contains) || !o.Participants.All(pseudonyms.Contains)
                || FindingWording.FirstDisallowed(o.Text) is not null)
            {
                return false;
            }

            var cited = o.Evidence.ToHashSet(StringComparer.Ordinal);
            var citedPatterns = patterns.Where(p => p.Utterances.Any(cited.Contains)).ToList();
            var shown = cited.Select(id => speakers[id])
                .Concat(examples.Where(f => cited.Contains(f.Evidence[0])).SelectMany(f => f.Participants))
                .Concat(citedPatterns.SelectMany(p => p.Participants))
                .ToHashSet(StringComparer.Ordinal);
            // A pseudonym in the text is one the point names, or someone mentioned in a cited utterance: a workspace
            // person who wasn't there (M4 Step 0) is talked about, never a participant, and comes back as a name too.
            var mentioned = cited.SelectMany(id => PseudonymText.In(texts[id])).ToHashSet(StringComparer.Ordinal);
            return o.Participants.All(shown.Contains)
                && PseudonymText.In(o.Text).All(m => o.Participants.Contains(m) || mentioned.Contains(m))
                && (o.Pattern is null || citedPatterns.Any(p => p.Detector == o.Pattern));
        }

        var kept = result.Observations.Where(Supported).ToList();
        return result with { Observations = kept, Dropped = result.Dropped + result.Observations.Count - kept.Count };
    }
}
