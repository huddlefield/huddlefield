using System.Globalization;

namespace Huddlefield.Core;

/// <summary>
/// The action modes' stuck sequences that can be seen in move/follow/oppose/bystand codes and their order (M4 Step 3, A2+),
/// found in code and never by a model (ADR 0009). Covert opposition is left out: it happens off the record, and the
/// name implies hidden intent (rule 4). The thresholds are judgement calls, tested here; a change is a code review.
/// </summary>
public static class ActionModePatterns
{
    /// <summary>Fewest acts in a row, only moves and follows, for untested agreement.</summary>
    public const int AgreementActs = 6;

    /// <summary>Fewest moves, and fewest follows, inside an untested-agreement run.</summary>
    public const int AgreementEach = 2;

    /// <summary>Fewest acts in a row alternating move and oppose for a proposal-objection loop.</summary>
    public const int LoopActs = 4;

    /// <summary>Fewest moves in a row, none followed or opposed, for unanswered proposals.</summary>
    public const int UnansweredMoves = 3;

    /// <summary>Fewest acts of the same stuck sequence on each side of a bystand for a passed-over observation.</summary>
    public const int BystandSideActs = 3;

    /// <summary>Fewest people speaking in any of these patterns: one person alone is not a group sequence.</summary>
    public const int People = 2;

    private const string Move = "move";
    private const string Follow = "follow";
    private const string Oppose = "oppose";
    private const string Bystand = "bystand";

    public static PatternDetector UntestedAgreement { get; } = new(
        "action-modes.untested_agreement",
        "Untested agreement",
        [Move, Follow],
        p => Invariant($"{p.Utterances.Count} acts in a row were moves and follows, with no oppose or bystand."),
        FindAgreement);

    public static PatternDetector ProposalObjectionLoop { get; } = new(
        "action-modes.proposal_objection_loop",
        "Proposal-objection loop",
        [Move, Oppose],
        p => Invariant($"{p.Utterances.Count} acts in a row alternated between moves and opposes, with no follow or bystand."),
        FindLoop);

    public static PatternDetector UnansweredProposals { get; } = new(
        "action-modes.unanswered_proposals",
        "Unanswered proposals",
        [Move],
        p => Invariant($"{p.Utterances.Count} moves in a row, and nobody followed or opposed any of them."),
        FindUnanswered);

    public static PatternDetector PassedOverObservation { get; } = new(
        "action-modes.passed_over_observation",
        "Passed-over observation",
        [Move, Follow, Oppose, Bystand],
        _ => "A bystand was not taken up: the same sequence went on before and after it.",
        FindPassedOverObservation);

    private static List<DetectedPattern> FindAgreement(IReadOnlyList<LensFinding> acts) =>
    [
        .. Runs(acts, (_, a) => a.Code is Move or Follow)
            .Where(r => r.Count >= AgreementActs && r.Count(a => a.Code == Move) >= AgreementEach
                && r.Count(a => a.Code == Follow) >= AgreementEach)
            .Select(r => Pattern(UntestedAgreement.Id, r))
            .Where(HasPeople),
    ];

    private static List<DetectedPattern> FindLoop(IReadOnlyList<LensFinding> acts) =>
    [
        .. Runs(acts, Alternates)
            .Where(r => r.Count >= LoopActs)
            .Select(r => Pattern(ProposalObjectionLoop.Id, r))
            .Where(HasPeople),
    ];

    // A move counts as taken up when any act cites it as the move it follows or opposes; a taken-up move ends a run, so
    // the unanswered moves around it still count.
    private static List<DetectedPattern> FindUnanswered(IReadOnlyList<LensFinding> acts)
    {
        var cited = acts.SelectMany(a => a.Evidence.Skip(1)).ToHashSet(StringComparer.Ordinal);
        return
        [
            .. Runs(acts, (_, a) => a.Code == Move && !cited.Contains(a.Evidence[0]))
                .Where(r => r.Count >= UnansweredMoves)
                .Select(r => Pattern(UnansweredProposals.Id, r))
                .Where(HasPeople),
        ];
    }

    // The same stuck shape (moves and follows, or alternating moves and opposes) runs on both sides of a bystand that
    // no act cites. Each side holds both acts of its shape: moves alone around a bystand are not agreement going on.
    private static List<DetectedPattern> FindPassedOverObservation(IReadOnlyList<LensFinding> acts)
    {
        var cited = acts.SelectMany(a => a.Evidence.Skip(1)).ToHashSet(StringComparer.Ordinal);
        var found = new List<DetectedPattern>();
        for (var i = 0; i < acts.Count; i++)
        {
            if (acts[i].Code != Bystand || cited.Contains(acts[i].Evidence[0]))
            {
                continue;
            }

            foreach (var shape in new Func<LensFinding?, LensFinding, bool>[] { (_, a) => a.Code is Move or Follow, Alternates })
            {
                var before = Extend(acts, i - 1, -1, shape);
                var after = Extend(acts, i + 1, +1, shape);
                if (before.Count >= BystandSideActs && after.Count >= BystandSideActs && HasBothActs(before) && HasBothActs(after))
                {
                    var pattern = Pattern(PassedOverObservation.Id, [.. before, acts[i], .. after]);
                    if (HasPeople(pattern))
                    {
                        found.Add(pattern);
                    }

                    break;
                }
            }
        }

        return found;
    }

    private static bool HasBothActs(List<LensFinding> side) => side.Select(a => a.Code).Distinct(StringComparer.Ordinal).Count() >= 2;

    private static bool Alternates(LensFinding? previous, LensFinding act) =>
        act.Code is Move or Oppose && (previous is null || previous.Code != act.Code);

    // Maximal runs of consecutive acts where each act belongs given the act before it in the run (null for the first).
    private static List<List<LensFinding>> Runs(IReadOnlyList<LensFinding> acts, Func<LensFinding?, LensFinding, bool> belongs)
    {
        var runs = new List<List<LensFinding>>();
        List<LensFinding>? run = null;
        foreach (var act in acts)
        {
            if (run is not null && belongs(run[^1], act))
            {
                run.Add(act);
                continue;
            }

            run = belongs(null, act) ? [act] : null;
            if (run is not null)
            {
                runs.Add(run);
            }
        }

        return runs;
    }

    // The run that starts next to a bystand and extends away from it (step -1 or +1), in transcript order.
    private static List<LensFinding> Extend(IReadOnlyList<LensFinding> acts, int start, int step, Func<LensFinding?, LensFinding, bool> belongs)
    {
        var run = new List<LensFinding>();
        for (var i = start; i >= 0 && i < acts.Count; i += step)
        {
            if (step > 0 && belongs(run.Count == 0 ? null : run[^1], acts[i]))
            {
                run.Add(acts[i]);
            }
            else if (step < 0 && belongs(null, acts[i]) && (run.Count == 0 || belongs(acts[i], run[0])))
            {
                // Walking backwards: the act already in the run comes after this one.
                run.Insert(0, acts[i]);
            }
            else
            {
                break;
            }
        }

        return run;
    }

    private static DetectedPattern Pattern(string detector, IReadOnlyList<LensFinding> run) => new(
        detector,
        [.. run.Select(a => a.Evidence[0])],
        [.. run.SelectMany(a => a.Participants).Distinct(StringComparer.Ordinal)]);

    private static bool HasPeople(DetectedPattern pattern) => pattern.Participants.Count >= People;

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
