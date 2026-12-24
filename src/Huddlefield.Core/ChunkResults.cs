namespace Huddlefield.Core;

/// <summary>
/// Turns the answers to one lens's chunk calls into one lens result (M4 Step 7), all or nothing: stored results always
/// cover the whole meeting, so trends compare like with like. Evidence, reply targets and patterns are checked
/// afterwards against the whole session, as for a session sent in one call.
/// </summary>
public static class ChunkResults
{
    /// <summary>
    /// Failed if any chunk failed (worth a retry only if every failed chunk is and none was inconclusive); otherwise
    /// inconclusive if any chunk was; the reason names the first such chunk and counts the others. Chunks skipped
    /// because another one stopped are not counted. Otherwise completed with every chunk's findings: a finding that
    /// codes a context utterance is left out uncounted (the chunk before codes it), and one that cites an id its chunk
    /// wasn't sent is dropped and counted (rule 3). Attempts and usage add up; the answering model is the one that
    /// answered most chunks, the requested one on a tie.
    /// </summary>
    /// <param name="lens">The lens whose chunks ran.</param>
    /// <param name="chunks">The chunks sent, in order.</param>
    /// <param name="results">One result per chunk, in the same order; <see cref="LensStatus.Skipped"/> for a chunk not
    /// sent because another one stopped.</param>
    public static LensResult Merge(LensDefinition lens, IReadOnlyList<RedactedSession> chunks, IReadOnlyList<LensResult> results)
    {
        ArgumentNullException.ThrowIfNull(lens);
        ArgumentNullException.ThrowIfNull(chunks);
        ArgumentNullException.ThrowIfNull(results);
        if (chunks.Count != results.Count || chunks.Count == 0)
        {
            throw new ArgumentException($"{chunks.Count} chunks but {results.Count} results.", nameof(results));
        }

        // A session sent whole is checked against itself afterwards, as before chunking existed.
        if (chunks.Count == 1)
        {
            return results[0];
        }

        var attempts = results.Sum(r => r.Attempts);
        var usage = results.Select(r => r.Usage).OfType<LensUsage>().Aggregate((LensUsage?)null, (total, u) => total?.Add(u) ?? u);
        var answered = results.Select(r => r.AnsweredModel).OfType<string>()
            .GroupBy(m => m, StringComparer.Ordinal)
            .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key == lens.Model).Select(g => g.Key).FirstOrDefault();

        var stopped = results.Index().Where(r => r.Item.Status is LensStatus.Failed or LensStatus.Inconclusive).ToList();
        if (stopped.Count > 0)
        {
            // Failed if any chunk failed; the reason quotes the chunk a later run can't get past, if there is one, so the
            // coach reads what actually needs fixing.
            var failed = stopped.Where(r => r.Item.Status == LensStatus.Failed).ToList();
            var blocking = stopped.Where(r => r.Item.Status == LensStatus.Inconclusive || !r.Item.CanRetry).ToList();
            var (index, quoted) = blocking.Count > 0 ? blocking[0] : stopped[0];
            var others = stopped.Count - 1;
            var reason = $"{Describe(chunks, index)}: {quoted.Reason}"
                + (others > 0 ? $" {others} other {(others == 1 ? "chunk" : "chunks")} did not complete either." : "");
            return new LensResult(lens.Id, failed.Count > 0 ? LensStatus.Failed : LensStatus.Inconclusive, [], 0, attempts, reason, usage,
                Model: lens.Model, AnsweredModel: answered, CanRetry: blocking.Count == 0);
        }

        var kept = results.Select((r, i) => KeepOwnUtterances(r, chunks[i])).ToList();
        return new LensResult(lens.Id, LensStatus.Completed, [.. kept.SelectMany(r => r.Findings)], kept.Sum(r => r.DroppedFindings), attempts,
            null, usage, kept.Sum(r => r.DroppedForWording), lens.Model, answered);
    }

    // "Chunk 2 of 4 (utterances 151–300 of 600)": by position, since the report never shows utterance ids.
    private static string Describe(IReadOnlyList<RedactedSession> chunks, int index)
    {
        var first = chunks.Take(index).Sum(c => c.CodedUtterances.Count()) + 1;
        var last = first + chunks[index].CodedUtterances.Count() - 1;
        var total = chunks.Sum(c => c.CodedUtterances.Count());
        return $"Chunk {index + 1} of {chunks.Count} (utterances {first}–{last} of {total})";
    }

    // A chunk codes only its own utterances. Coding a context utterance is the expected overlap: left out, not counted
    // as a drop. Citing an id the chunk was never sent (another chunk's, or made up), as the coded utterance or as any
    // other evidence such as a reply target, is an evidence failure: dropped and counted (rule 3). Findings without
    // evidence are left for the evidence check, which drops and counts them.
    private static LensResult KeepOwnUtterances(LensResult result, RedactedSession chunk)
    {
        var sent = chunk.Utterances.Select(u => u.Id).ToHashSet(StringComparer.Ordinal);
        var context = chunk.Utterances.Take(chunk.ContextUtterances).Select(u => u.Id).ToHashSet(StringComparer.Ordinal);
        var onContext = result.Findings.Count(f => f.Evidence.Count > 0 && context.Contains(f.Evidence[0]));
        var kept = result.Findings
            .Where(f => f.Evidence.Count == 0 || (!context.Contains(f.Evidence[0]) && f.Evidence.All(sent.Contains)))
            .ToList();
        return result with { Findings = kept, DroppedFindings = result.DroppedFindings + result.Findings.Count - onContext - kept.Count };
    }
}
