using System.Globalization;

namespace Huddlefield.Core;

/// <summary>
/// The fixed analysis order (rule 1), in one place: validate → consent (rule 5) → redact → metrics → lenses →
/// validate findings → detect patterns (ADR 0009) → synthesize (ADR 0010) → re-identify. Rendering stays with the
/// caller.
/// </summary>
/// <param name="redactor">The privacy step.</param>
/// <param name="createLensRunner">Called only when at least one lens runs, so a plain analysis never needs a
/// model client or an API key.</param>
/// <param name="createSynthesisRunner">Called only when a summary is made; null for no summary.</param>
public sealed class AnalysisPipeline(IRedactor redactor, Func<ILensRunner> createLensRunner, Func<ISynthesisRunner>? createSynthesisRunner = null)
{
    /// <summary>Lens calls in flight at once. Each lens is one independent call, so they overlap; the cap keeps a
    /// long lens list from bursting past the API's rate limits (the SDK still retries a 429 or 529).</summary>
    public const int MaxParallelLensCalls = 4;

    /// <param name="session">The session, with workspace pseudonyms when its speakers are linked (ADR 0007).</param>
    /// <param name="lenses">Lenses to run after turn-taking.</param>
    /// <param name="consents">Participant id → that person's newest consent record; absent means none (rule 5).</param>
    /// <param name="cancellationToken">Cancels model calls.</param>
    public Task<AnalysisResult> AnalyzeAsync(
        Session session, IReadOnlyList<LensDefinition> lenses, IReadOnlyDictionary<string, ConsentRecord> consents,
        CancellationToken cancellationToken) =>
        AnalyzeAsync(session, lenses, consents, null, cancellationToken);

    /// <param name="session">The session, with workspace pseudonyms when its speakers are linked (ADR 0007).</param>
    /// <param name="lenses">Lenses to run after turn-taking.</param>
    /// <param name="consents">Participant id → that person's newest consent record; absent means none (rule 5).</param>
    /// <param name="synthesis">The summary call to make when <see cref="Synthesis.FewestLenses"/> or more lenses
    /// completed (ADR 0010); null for none.</param>
    /// <param name="cancellationToken">Cancels model calls.</param>
    public async Task<AnalysisResult> AnalyzeAsync(
        Session session, IReadOnlyList<LensDefinition> lenses, IReadOnlyDictionary<string, ConsentRecord> consents,
        SynthesisDefinition? synthesis, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(lenses);
        ArgumentNullException.ThrowIfNull(consents);

        var problems = SessionValidator.Validate(session);
        if (problems.Count > 0)
        {
            return new AnalysisResult(problems, null, [], []);
        }

        // Rule 5, before anything is redacted, measured or sent: a speaker without group consent stops the run.
        var consent = ConsentPolicy.Check(session, consents, lenses);
        if (consent.Blocked.Count > 0)
        {
            return new AnalysisResult([], null, [], consent.Blocked);
        }

        var redaction = redactor.Redact(session);
        var turnTaking = TurnTakingMetrics.Calculate(session);

        var results = new LensResult[lenses.Count];
        var calls = new List<int>();
        for (var i = 0; i < lenses.Count; i++)
        {
            var lens = lenses[i];

            // A lens runs only if every speaker agreed to its scope; nothing about anyone is sent for it otherwise.
            if (consent.SkipsFor(lens.Id) is { Count: > 0 } missing)
            {
                var names = string.Join(", ", missing.Select(g => g.Participant.DisplayLabel));
                results[i] = new LensResult(lens.Id, LensStatus.Skipped, [], 0, 0,
                    $"The lens needs {ConsentNames.Of(lens.ConsentScope)} consent from everyone; missing for {names}.");
            }
            else if (UnmetRequirement(lens.Requirements, session) is { } unmet)
            {
                results[i] = new LensResult(lens.Id, LensStatus.Skipped, [], 0, 0, unmet);
            }
            else
            {
                calls.Add(i);
            }
        }

        // A long session is split per lens (M4 Step 7); every chunk of every lens shares the one cap. The calls overlap,
        // but each answer lands in its own slot, and each lens's chunks are merged, checked against the whole session
        // and re-identified in lens order, so the order and what is done to each answer stay fixed (rule 1).
        if (calls.Count > 0)
        {
            var chunks = calls.ToDictionary(i => i, i => lenses[i].Chunking is { } chunking
                ? SessionChunks.Split(redaction.Session, chunking)
                : [redaction.Session]);
            var answers = calls.ToDictionary(i => i, i => new LensResult[chunks[i].Count]);

            // A call that throws (a bug, not an API failure: the runner returns those as Failed) stops the others, so
            // no further paid calls run for a result that is thrown away. One runner serves them all. Each lens's first
            // chunk goes first, so every lens is under way before any lens's second chunk; chunks that start while it still
            // runs can't read its prompt cache (parallel requests don't share one), later ones can. Once a chunk of a lens fails or
            // is inconclusive, the merge discards that lens's answers, so its chunks not yet sent are skipped.
            var runner = createLensRunner();
            var order = calls.Select(i => (Lens: i, Chunk: 0))
                .Concat(calls.SelectMany(i => Enumerable.Range(1, chunks[i].Count - 1).Select(c => (Lens: i, Chunk: c))));
            var stoppedLenses = new System.Collections.Concurrent.ConcurrentDictionary<int, bool>();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            using var gate = new SemaphoreSlim(MaxParallelLensCalls);
            await Task.WhenAll(order.Select(async call =>
            {
                await gate.WaitAsync(stop.Token).ConfigureAwait(false);
                try
                {
                    var lens = lenses[call.Lens];
                    if (stoppedLenses.ContainsKey(call.Lens))
                    {
                        answers[call.Lens][call.Chunk] = new LensResult(lens.Id, LensStatus.Skipped, [], 0, 0, "Another chunk of this lens did not complete.");
                        return;
                    }

                    var answer = await runner.RunAsync(lens, chunks[call.Lens][call.Chunk], stop.Token).ConfigureAwait(false);
                    answers[call.Lens][call.Chunk] = answer;
                    if (answer.Status is LensStatus.Failed or LensStatus.Inconclusive)
                    {
                        stoppedLenses.TryAdd(call.Lens, true);
                    }
                }
                // As in StructuredCall: after the caller's cancellation any exception is just the stop going through; any
                // other exception, a stray cancellation included, is a bug that stops the remaining calls.
                catch (Exception) when (!cancellationToken.IsCancellationRequested)
                {
                    await stop.CancelAsync().ConfigureAwait(false);
                    throw;
                }
                finally
                {
                    gate.Release();
                }
            })).ConfigureAwait(false);

            foreach (var i in calls)
            {
                var lens = lenses[i];
                var merged = ChunkResults.Merge(lens, chunks[i], answers[i]);
                results[i] = DetectPatterns(KeepAllowedWording(KeepSupportedFindings(merged, redaction.Session, lens.Shape)), lens, redaction.Session);
            }
        }

        // The summary reads the checked results while they still carry pseudonyms (rule 2, ADR 0010); names come back
        // for the lenses and the summary together, last.
        var summary = await SynthesizeAsync(synthesis, redaction, turnTaking, lenses, results, cancellationToken).ConfigureAwait(false);
        foreach (var i in calls)
        {
            results[i] = Reidentify(results[i], redaction.Reidentifier);
        }

        return new AnalysisResult([], turnTaking, results, [], summary is null ? null : Reidentify(summary, redaction.Reidentifier), redaction);
    }

    private async Task<SynthesisResult?> SynthesizeAsync(
        SynthesisDefinition? synthesis, Redaction redaction, TurnTakingResult turnTaking, IReadOnlyList<LensDefinition> lenses,
        IReadOnlyList<LensResult> results, CancellationToken cancellationToken)
    {
        var completed = lenses.Zip(results).Where(r => r.Second.Status == LensStatus.Completed).ToList();
        if (synthesis is null || createSynthesisRunner is null || completed.Count < Synthesis.FewestLenses)
        {
            return null;
        }

        // The summary is optional and never stored, so nothing in it may cost the paid lens results: an error becomes a
        // failed summary. Only the caller's cancellation still stops the run.
        try
        {
            var notCompleted = lenses.Zip(results).Where(r => r.Second.Status != LensStatus.Completed).ToList();
            var input = Synthesis.BuildInput(redaction.Session, turnTaking, redaction.Reidentifier, completed, notCompleted);

            // Nothing to cite (no findings, no patterns): every point would have to be dropped, so no paid call.
            if (input.CitableIds.Count == 0)
            {
                return null;
            }

            var answer = await createSynthesisRunner().RunAsync(synthesis, input, cancellationToken).ConfigureAwait(false);
            return Synthesis.KeepSupported(answer, input, redaction.Session);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return new SynthesisResult(LensStatus.Failed, [], 0, 0, $"The summary call failed unexpectedly ({ex.GetType().Name}).", null,
                synthesis.Model, null, synthesis.Version);
        }
    }

    private static string? UnmetRequirement(LensRequirements requirements, Session session)
    {
        if (requirements.NeedsTimestamps && session.Utterances.Any(u => u.StartSeconds is null))
        {
            return "The lens needs timestamps on every utterance.";
        }

        var starts = session.Utterances.Select(u => u.StartSeconds).OfType<double>().ToList();
        var ends = session.Utterances.Select(u => u.EndSeconds ?? u.StartSeconds).OfType<double>().ToList();
        var duration = starts.Count > 0 && ends.Count > 0 ? ends.Max() - starts.Min() : 0;
        return duration < requirements.MinimumDurationSeconds
            ? string.Create(CultureInfo.InvariantCulture,
                $"The lens needs at least {requirements.MinimumDurationSeconds:0.#} s of conversation; this session has {duration:0.#} s.")
            : null;
    }

    // Rule 3: a finding counts only if it cites at least one utterance, every id and pseudonym it names exists, and
    // the speaker of the utterance it codes (its first evidence) is among its participants. A reply also needs its
    // target (second evidence): an earlier utterance by someone else, with participants exactly [replier, target's
    // speaker], so who replied to whom comes from code, not from the model.
    private static LensResult KeepSupportedFindings(LensResult result, RedactedSession session, FindingShape shape)
    {
        var speakers = session.Utterances.ToDictionary(u => u.Id, u => u.Pseudonym, StringComparer.Ordinal);
        var position = session.Utterances.Select((u, i) => (u.Id, i)).ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);
        var pseudonyms = session.Participants.Select(p => p.Pseudonym).ToHashSet(StringComparer.Ordinal);
        bool IsReply(LensFinding f) =>
            f.Evidence.Count > 1
            && position[f.Evidence[1]] < position[f.Evidence[0]]
            && speakers[f.Evidence[1]] != speakers[f.Evidence[0]]
            && f.Participants.SequenceEqual([speakers[f.Evidence[0]], speakers[f.Evidence[1]]], StringComparer.Ordinal);
        var kept = result.Findings
            .Where(f => f.Evidence.Count > 0
                && f.Evidence.All(speakers.ContainsKey)
                && f.Participants.All(pseudonyms.Contains)
                && f.Participants.Contains(speakers[f.Evidence[0]])
                && (shape != FindingShape.Replies || IsReply(f)))
            .ToList();
        return result with
        {
            Findings = kept,
            DroppedFindings = result.DroppedFindings + result.Findings.Count - kept.Count,
        };
    }

    // Rule 4: a finding whose rationale labels a person instead of describing behaviour is dropped, counted apart.
    private static LensResult KeepAllowedWording(LensResult result)
    {
        var kept = result.Findings.Where(f => FindingWording.FirstDisallowed(f.Rationale) is null).ToList();
        return result with
        {
            Findings = kept,
            DroppedForWording = result.DroppedForWording + result.Findings.Count - kept.Count,
        };
    }

    // Patterns come only from findings that passed both checks, found in code (ADR 0009); the model never names one.
    private static LensResult DetectPatterns(LensResult result, LensDefinition lens, RedactedSession session) =>
        result.Status != LensStatus.Completed || lens.Patterns.Count == 0
            ? result
            : result with
            {
                Patterns = PatternDetectors.Detect(lens.Patterns, ActSequence.Order([.. session.Utterances.Select(u => u.Id)], result.Findings)),
            };

    // Participants become ids (so equal display labels never merge); the rationale, being prose, gets names.
    private static LensResult Reidentify(LensResult result, IReidentifier reidentifier) => result with
    {
        Patterns = [.. result.Patterns.Select(p => p with { Participants = [.. p.Participants.Select(id => ParticipantId(id, reidentifier))] })],
        Findings = [.. result.Findings.Select(f => f with
        {
            Participants = [.. f.Participants.Select(p => ParticipantId(p, reidentifier))],
            Rationale = reidentifier.Reidentify(f.Rationale),
        })],
    };

    private static SynthesisResult Reidentify(SynthesisResult result, IReidentifier reidentifier) => result with
    {
        Observations = [.. result.Observations.Select(o => o with
        {
            Participants = [.. o.Participants.Select(p => ParticipantId(p, reidentifier))],
            Text = reidentifier.Reidentify(o.Text),
        })],
    };

    private static string ParticipantId(string pseudonym, IReidentifier reidentifier) =>
        reidentifier.ParticipantId(pseudonym)
            ?? throw new InvalidOperationException($"Pseudonym {pseudonym} passed validation but has no participant.");
}
