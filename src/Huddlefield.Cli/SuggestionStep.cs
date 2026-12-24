using System.Globalization;
using Huddlefield.Core;
using Huddlefield.Llm;
using Huddlefield.Reports;
using Huddlefield.Store;

namespace Huddlefield.Cli;

/// <summary>
/// The remedy selection of <c>analyze --suggest</c> (ADR 0012, M5 Step 5): for the first
/// <see cref="RemedySelection.MaxPerRun"/> playbook matches, one bounded call that picks one or two of the entry's
/// remedies from redacted lines of this meeting (rule 2), checked in code (<see cref="RemedySelection.KeepSupported"/>,
/// rules 3 and 4). The answer goes to the report's coach-only Suggestions section (Step 7) with names restored and is
/// stored as ids only (<see cref="SuggestionStore"/>, never the explanation). A match whose entry already has an open
/// suggestion for the same subject from another meeting is not suggested again. Nothing here fails the run.
/// </summary>
internal static class SuggestionStep
{
    /// <param name="matches">The playbook matches, in matcher order.</param>
    /// <param name="identity">Who is who in this meeting, for the subject and the names in the message.</param>
    /// <param name="sessionId">The stored id of this meeting.</param>
    /// <param name="result">This run's analysis, with its redaction.</param>
    /// <param name="lenses">The lenses this run asked for.</param>
    /// <param name="request">The command's arguments; <c>--model</c> applies to the call as to every lens.</param>
    /// <param name="createRunner">Called only when a call is actually made; null without <c>--suggest</c>, when each match
    /// that would be sent gets "run analyze with --suggest" and the others keep their own reason (still open, …).</param>
    /// <param name="error">Receives the notes: failures and problems.</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    /// <returns>The kept suggestions, and every other match with why it has none, in matcher order.</returns>
    public static async Task<(IReadOnlyList<SuggestionShown> Made, IReadOnlyList<NotSuggested> NotSuggested)> ReportAsync(
        IReadOnlyList<PlaybookMatch> matches, IReadOnlyDictionary<Guid, IReadOnlySet<ConsentScope>> consents, IdentityOutcome identity,
        Guid sessionId, AnalysisResult result,
        IReadOnlyList<LensDefinition> lenses, AnalyzeRequest request, Func<ISelectionRunner>? createRunner, TextWriter error,
        CancellationToken cancellationToken)
    {
        var made = new SuggestionShown?[matches.Count];
        var reasons = new string?[matches.Count];
        await TryAsync(matches, consents, identity, sessionId, result, lenses, request, createRunner, made, reasons, error, cancellationToken)
            .ConfigureAwait(false);
        var notSuggested = new List<NotSuggested>();
        for (var i = 0; i < matches.Count; i++)
        {
            if (made[i] is null)
            {
                notSuggested.Add(new NotSuggested(matches[i].Entry.Id, PlaybookStep.SubjectOf(matches[i], identity), reasons[i] ?? (createRunner is null ? WithSuggest : "no suggestion this run (see the note on stderr)")));
            }
        }

        return ([.. made.OfType<SuggestionShown>()], notSuggested);
    }

    private const string WithSuggest = "run analyze with --suggest to pick remedies (paid)";

    private static async Task TryAsync(
        IReadOnlyList<PlaybookMatch> matches, IReadOnlyDictionary<Guid, IReadOnlySet<ConsentScope>> consents, IdentityOutcome identity, Guid sessionId, AnalysisResult result,
        IReadOnlyList<LensDefinition> lenses, AnalyzeRequest request, Func<ISelectionRunner>? createRunner, SuggestionShown?[] made,
        string?[] reasons, TextWriter error, CancellationToken cancellationToken)
    {
        if (matches.Count == 0 || request.PlaybookFolder is null || result.Redaction is not { } redaction)
        {
            return;
        }

        SelectionDefinition? selection = null;
        try
        {
            var models = ModelCatalog.Load(request.LensesRoot);
            selection = createRunner is null ? null : SelectionLoader.Load(models, Path.Combine(request.PlaybookFolder, SelectionLoader.FolderName));
            // AnalyzeCommand has already rejected a --model that isn't in the catalog (and one without --lens).
            if (selection is not null && request.Model is not null && models.Find(request.Model) is { } chosen)
            {
                selection = selection with { Model = chosen.Id };
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            await error.WriteLineAsync($"Note: no suggestions this run: {ex.Message}").ConfigureAwait(false);
            return;
        }

        // The matches were just read from this store; if it can't be used now, nothing could be checked or stored, so
        // nothing is paid for.
        if (await StoreAccess.FullPathAsync(request.DatabasePath, error).ConfigureAwait(false) is not { } fullPath)
        {
            return;
        }

        StoreDatabase database;
        try
        {
            database = await StoreDatabase.OpenAsync(fullPath, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (StoreAccess.IsStoreError(ex))
        {
            await error.WriteLineAsync($"Note: no suggestions this run: {StoreAccess.CantUse(fullPath, ex)}").ConfigureAwait(false);
            return;
        }

        await using (database.ConfigureAwait(false))
        {
            await SuggestAsync(matches, consents, identity, sessionId, result, redaction, lenses, selection, database, fullPath, createRunner, made, reasons, error,
                cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task SuggestAsync(
        IReadOnlyList<PlaybookMatch> matches, IReadOnlyDictionary<Guid, IReadOnlySet<ConsentScope>> consents, IdentityOutcome identity, Guid sessionId, AnalysisResult result, Redaction redaction,
        IReadOnlyList<LensDefinition> lenses, SelectionDefinition? selection, StoreDatabase database, string fullPath,
        Func<ISelectionRunner>? createRunner, SuggestionShown?[] made, string?[] reasons, TextWriter error, CancellationToken cancellationToken)
    {
        Workspace? workspace;
        try
        {
            workspace = await WorkspaceStore.FindAsync(database, identity.Workspace, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (StoreAccess.IsStoreError(ex))
        {
            await error.WriteLineAsync($"Note: no suggestions this run: {StoreAccess.CantUse(fullPath, ex)}").ConfigureAwait(false);
            return;
        }

        if (workspace is null)
        {
            // The workspace was there when this run linked its speakers; someone removed it since.
            await error.WriteLineAsync($"Note: no suggestions this run: workspace '{identity.Workspace}' is no longer in the store.")
                .ConfigureAwait(false);
            return;
        }

        var completed = result.Lenses
            .Where(r => r.Status == LensStatus.Completed)
            .Join(lenses, r => r.LensId, l => l.Id, (r, l) => (Lens: l, Result: r), StringComparer.Ordinal)
            .ToList();
        ISelectionRunner? runner = null;
        var calls = 0;
        // A pattern is cited only if the matcher counted it: everyone it names grants group, as the matcher read it (rule 5).
        bool GrantsGroup(string participant) =>
            identity.PersonIds.TryGetValue(participant, out var person)
            && consents.TryGetValue(person, out var scopes) && scopes.Contains(ConsentScope.Group);
        for (var i = 0; i < matches.Count; i++)
        {
            var match = matches[i];
            var label = PlaybookStep.Label(match, identity);
            string? subject = null;
            if (match.PersonId is { } personId && (subject = PlaybookStep.ParticipantOf(personId, identity)) is null)
            {
                reasons[i] = "the person is not in this meeting";
                continue;
            }

            // While a suggestion's check is open, the entry isn't suggested again for the same subject (ADR 0012).
            DateOnly? open;
            bool isChecked;
            try
            {
                open = await SuggestionStore.FindOpenAsync(database, workspace, match.Entry.Id, match.PersonId, sessionId, cancellationToken)
                    .ConfigureAwait(false);
                isChecked = open is null && await SuggestionStore.IsCheckedAsync(database, workspace, sessionId, match.Entry.Id, match.PersonId, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (StoreAccess.IsStoreError(ex))
            {
                await error.WriteLineAsync($"Note: no suggestion for {label}: {StoreAccess.CantUse(fullPath, ex)}").ConfigureAwait(false);
                continue;
            }

            if (open is not null)
            {
                reasons[i] = $"the one from {open.Value.ToString(DateOption.Format, CultureInfo.InvariantCulture)} is still open";
                continue;
            }

            // A checked suggestion is never replaced, so a new call for this meeting would be paid for nothing.
            // PlaybookMatcher doesn't match while a later meeting would check it (M6 Step 0), so this is reached when the
            // stored status outlives what it was decided on: a later session's rows deleted, or someone in its pattern no
            // longer granting group (its count becomes a lower bound). Don't remove it as unreachable.
            if (isChecked)
            {
                reasons[i] = "this meeting's suggestion has already been checked";
                continue;
            }

            string? line = null;
            (SelectionInput Input, SelectionResult Answer)? kept = null;
            try
            {
                var input = RemedySelection.BuildInput(match, sessionId, subject, redaction.Session, redaction.Reidentifier, completed, GrantsGroup);
                if (input.Evidence.Count == 0)
                {
                    reasons[i] = "this meeting has no lines to cite";
                    continue;
                }

                if (createRunner is null || selection is null)
                {
                    reasons[i] = WithSuggest;
                    continue;
                }

                // The cap counts calls made, so a match with nothing to cite or another reason doesn't use up a place.
                if (calls == RemedySelection.MaxPerRun)
                {
                    reasons[i] = $"not suggested this run (at most {RemedySelection.MaxPerRun} per run)";
                    continue;
                }

                try
                {
                    runner ??= createRunner();
                }
                catch (InvalidOperationException ex)
                {
                    // No API key: no later match can be suggested either.
                    await error.WriteLineAsync($"Note: no suggestions this run: {ex.Message}").ConfigureAwait(false);
                    return;
                }

                calls++;
                var answer = RemedySelection.KeepSupported(
                    await runner.RunAsync(selection, input, cancellationToken).ConfigureAwait(false), input);
                if (answer.Status == LensStatus.Completed)
                {
                    made[i] = new SuggestionShown(match.Entry, PlaybookStep.SubjectOf(match, identity), answer.RemedyIds,
                        redaction.Reidentifier.Reidentify(answer.Explanation), answer.Evidence);
                    kept = (input, answer);
                }
                else
                {
                    line = $"Note: no suggestion for {label} ({answer.Status.ToString().ToLowerInvariant()}): {answer.Reason}";
                }
            }
            // As for the summary: any failure but the caller's own stop is a note, and nothing is stored for it.
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                line = $"Note: no suggestion for {label}: the call failed unexpectedly ({ex.GetType().Name}).";
            }

            if (line is not null)
            {
                await error.WriteLineAsync(line).ConfigureAwait(false);
            }

            if (kept is { } k)
            {
                var toStore = ToStore(match, sessionId, k.Input, k.Answer, redaction.Reidentifier, identity);
                if (await StoreAsync(database, workspace, toStore, label, fullPath, error, cancellationToken).ConfigureAwait(false)
                    == SuggestionSaved.ConsentChanged)
                {
                    // Someone it names withdrew, or the target's consent changed, during this run: don't show it either.
                    made[i] = null;
                    reasons[i] = "the consent it relies on changed during this run";
                }
            }
        }
    }

    // The target and the people whose lines it cites, as stored people: pseudonym -> participant -> person.
    private static SuggestionToStore ToStore(
        PlaybookMatch match, Guid sessionId, SelectionInput input, SelectionResult answer, IReidentifier reidentifier, IdentityOutcome identity)
    {
        var cited = RemedySelection.CitedSpeakers(input, answer)
            .Select(reidentifier.ParticipantId)
            .Select(participant => participant is not null && identity.PersonIds.TryGetValue(participant, out var person) ? person : (Guid?)null)
            .OfType<Guid>();
        IEnumerable<Guid> target = match.PersonId is { } personId ? [personId] : [];
        return new SuggestionToStore(
            sessionId, match.PersonId, match.Entry.Id, match.Entry.Version, answer.RemedyIds, answer.Evidence, answer.Version, answer.Model,
            answer.AnsweredModel, [.. target.Concat(cited).Distinct()], match.PatternLenses);
    }

    // The save's outcome; null when nothing was saved for another reason (named no stored person, store error).
    private static async Task<SuggestionSaved?> StoreAsync(
        StoreDatabase database, Workspace workspace, SuggestionToStore suggestion, string label, string fullPath, TextWriter error,
        CancellationToken cancellationToken)
    {
        string? problem;
        SuggestionSaved? saved = null;
        if (suggestion.People.Count == 0)
        {
            // Cited lines always have a speaker, so this means none of them is a stored person: keep nothing we can't delete.
            problem = "it names no stored person";
        }
        else
        {
            try
            {
                saved = await SuggestionStore.SaveAsync(database, workspace, suggestion, cancellationToken).ConfigureAwait(false);
                problem = saved switch
                {
                    SuggestionSaved.Stored => null,
                    SuggestionSaved.ConsentChanged => "the consent it relies on changed during this run",
                    _ => "this meeting's suggestion for it has already been checked",
                };
            }
            catch (Exception ex) when (StoreAccess.IsStoreError(ex))
            {
                problem = StoreAccess.CantUse(fullPath, ex);
            }
        }

        if (problem is not null)
        {
            var shown = saved == SuggestionSaved.ConsentChanged ? "not shown or stored" : "shown but not stored";
            await error.WriteLineAsync($"Note: the suggestion for {label} was {shown}: {problem}").ConfigureAwait(false);
        }

        return saved;
    }
}
