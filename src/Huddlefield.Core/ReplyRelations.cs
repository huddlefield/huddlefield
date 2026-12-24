namespace Huddlefield.Core;

/// <summary>
/// Who replies to whom, computed in code from validated reply findings for the <see cref="LensView.ReplyMatrix"/>
/// view (ADR 0009). Reply findings carry participants [replier, target's speaker] and evidence [reply, target]; the
/// pipeline drops any other shape (<see cref="FindingShape.Replies"/>).
/// </summary>
public static class ReplyRelations
{
    /// <summary>
    /// The code for not taking up another person's bid. An ignored question still counts as unanswered: after a
    /// question an answer is due, and its absence is what conversation analysis calls noticeable.
    /// </summary>
    public const string Ignores = "ignores";

    /// <summary>Replies counted per ordered pair, in the order of each pair's first reply.</summary>
    /// <param name="replies">Validated reply findings in transcript order.</param>
    /// <exception cref="ArgumentException">A finding does not name exactly a replier and a target.</exception>
    public static IReadOnlyList<ReplyPair> Pairs(IReadOnlyList<LensFinding> replies)
    {
        ArgumentNullException.ThrowIfNull(replies);
        var order = new List<(string From, string To)>();
        var counts = new Dictionary<(string From, string To), Dictionary<string, int>>();
        foreach (var reply in replies)
        {
            if (reply.Participants.Count != 2 || reply.Evidence.Count < 2)
            {
                throw new ArgumentException($"Finding coded '{reply.Code}' at {(reply.Evidence.Count > 0 ? reply.Evidence[0] : "no utterance")} is not a reply.", nameof(replies));
            }

            var key = (reply.Participants[0], reply.Participants[1]);
            if (!counts.TryGetValue(key, out var codes))
            {
                codes = new Dictionary<string, int>(StringComparer.Ordinal);
                counts[key] = codes;
                order.Add(key);
            }

            codes[reply.Code] = codes.GetValueOrDefault(reply.Code) + 1;
        }

        return [.. order.Select(k => new ReplyPair(k.From, k.To, counts[k]))];
    }

    /// <summary>
    /// Questions (as turn-taking counts them) that no coded reply took up, in transcript order; a reply coded
    /// <see cref="Ignores"/> does not take one up. A reply the lens left uncoded is missed, so the report says "coded".
    /// </summary>
    public static IReadOnlyList<Utterance> UnansweredQuestions(Session session, IReadOnlyList<LensFinding> replies)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(replies);
        var answered = replies
            .Where(r => r.Code != Ignores && r.Evidence.Count > 1)
            .Select(r => r.Evidence[1])
            .ToHashSet(StringComparer.Ordinal);
        return [.. session.Utterances.Where(u => TurnTakingMetrics.IsQuestion(u) && !answered.Contains(u.Id))];
    }
}
