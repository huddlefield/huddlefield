using Huddlefield.Core;
using Huddlefield.Llm;
using Huddlefield.Reports;
using Huddlefield.Store;

namespace Huddlefield.Cli;

/// <summary>
/// The playbook part of <c>analyze</c> (M5 Step 4): after the session is stored, load <c>playbook/</c> against every
/// shipped lens, check the stored suggestions (<see cref="CheckStep"/>, Step 6: only their status is stored), match each
/// entry's trigger against the stored history in code (<see cref="PlaybookMatcher"/>, which also checks consent, rule 5)
/// and return the matches and checks for the report's Suggestions section (Step 7). No model is called; the remedy
/// selection (<see cref="SuggestionStep"/>, with <c>--suggest</c>) builds on these matches.
/// </summary>
internal static class PlaybookStep
{
    /// <summary>Finds the matches and checks; writes why there are none this run to <paramref name="error"/>; never fails the run.</summary>
    /// <returns>The matches, in matcher order, and the checks; empty when there are none or they couldn't be found.</returns>
    /// <param name="currentLenses">The lenses that completed in this run; the only lens evidence for this session.</param>
    public static async Task<PlaybookOutcome> ReportAsync(
        IdentityOutcome identity, Session session, Guid sessionId, IReadOnlySet<string> currentLenses, AnalyzeRequest request,
        TextWriter error, CancellationToken cancellationToken)
    {
        if (request.PlaybookFolder is null)
        {
            return PlaybookOutcome.None;
        }

        // Matching only informs the coach for now, so a broken playbook or lens is a note, not a failed run (as for the
        // summary). Every lens is loaded, not only this run's, so a trigger naming another lens is still checked. A broken
        // lens folder is skipped with its own note (M5 close); an entry naming it then fails the playbook load as before.
        IReadOnlyList<LensDefinition> lenses;
        IReadOnlyList<PlaybookEntry> entries;
        try
        {
            (lenses, var skipped) = LensLoader.LoadAll(ModelCatalog.Load(request.LensesRoot), request.LensesRoot);
            foreach (var (folder, ex) in skipped)
            {
                await error.WriteLineAsync($"Note: the playbook skips lens folder {Path.GetFileName(folder)}: {ex.Message}")
                    .ConfigureAwait(false);
            }

            entries = PlaybookLoader.Load(request.PlaybookFolder, [.. lenses]);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            await error.WriteLineAsync($"Note: no playbook matches this run: {ex.Message}").ConfigureAwait(false);
            return PlaybookOutcome.None;
        }

        if (await StoreAccess.FullPathAsync(request.DatabasePath, error).ConfigureAwait(false) is not { } fullPath)
        {
            return PlaybookOutcome.None;
        }

        IReadOnlyList<CheckShown> checks = [];
        var hidden = 0;
        IReadOnlyList<PlaybookMatch> matches;
        Dictionary<Guid, IReadOnlySet<ConsentScope>> consents;
        try
        {
            await using var database = await StoreDatabase.OpenAsync(fullPath, cancellationToken).ConfigureAwait(false);
            if (await WorkspaceStore.FindAsync(database, identity.Workspace, cancellationToken).ConfigureAwait(false) is not { } workspace)
            {
                return PlaybookOutcome.None;
            }

            var people = (await PersonStore.ListAsync(database, workspace, cancellationToken).ConfigureAwait(false)).ToDictionary(p => p.Id);
            consents = (await ConsentStore.CurrentAsync(database, workspace, cancellationToken).ConfigureAwait(false))
                .ToDictionary(c => c.Key, c => c.Value.Scopes);
            var group = await TrendStore.GroupHistoryAsync(database, workspace, cancellationToken).ConfigureAwait(false);
            // Each person's trend is read once per run, for the look-back and the matcher alike.
            var trends = new Dictionary<Guid, IReadOnlyList<PersonSessionHistory>>();
            async Task<IReadOnlyList<PersonSessionHistory>> TrendAsync(Person person)
            {
                if (!trends.TryGetValue(person.Id, out var trend))
                {
                    trends[person.Id] = trend = await TrendStore.PersonHistoryAsync(database, workspace, person, cancellationToken).ConfigureAwait(false);
                }

                return trend;
            }

            var checkedSuggestions = new List<CheckedSuggestion>();
            try
            {
                await CheckStep.RunAsync(database, workspace, entries, lenses, people, consents, group, TrendAsync, checkedSuggestions, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (StoreAccess.IsStoreError(ex))
            {
                // The look-back informs the coach; matching can still go ahead without it. The checks done before the
                // error are still shown, so a status it stored is not lost from the report.
                await error.WriteLineAsync($"Note: couldn't check every earlier suggestion: {StoreAccess.CantUse(fullPath, ex)}").ConfigureAwait(false);
            }

            (checks, hidden) = Shown(checkedSuggestions, identity, sessionId, entries, group, people, consents);

            var histories = new List<PersonHistory>();
            foreach (var participant in session.Participants)
            {
                // Only people whose consent lets a suggestion read their trend have it read at all (rule 5; the matcher
                // checks again). A person missing from the store (e.g. merged away meanwhile) is left out.
                if (identity.PersonIds.TryGetValue(participant.Id, out var personId) && people.TryGetValue(personId, out var person)
                    && SuggestionConsent.AllowsAboutPerson(consents.GetValueOrDefault(personId)))
                {
                    histories.Add(new PersonHistory(personId, await TrendAsync(person).ConfigureAwait(false)));
                }
            }

            matches = PlaybookMatcher.Match(entries, lenses, sessionId, currentLenses, histories, group, consents);
        }
        catch (Exception ex) when (StoreAccess.IsStoreError(ex))
        {
            await error.WriteLineAsync($"Note: couldn't read earlier sessions for the playbook: {StoreAccess.CantUse(fullPath, ex)}").ConfigureAwait(false);
            return new PlaybookOutcome([], checks, hidden, PlaybookOutcome.None.Consents);
        }

        return new PlaybookOutcome(matches, checks, hidden, consents);
    }

    // The checks the report shows (M5 Step 7): each one that changed this run, and the latest per entry for each subject
    // of this meeting or the team, made in a meeting before this one. "Before" and "latest" follow the stored sessions'
    // order (date, then when analyzed), so a backfilled meeting shows no later suggestion and two meetings on one day
    // don't tie. A person's check only while their consent lets a suggestion be about them (rule 5, as for matching);
    // the others are only counted.
    private static (IReadOnlyList<CheckShown> Checks, int Hidden) Shown(
        List<CheckedSuggestion> all, IdentityOutcome identity, Guid sessionId, IReadOnlyList<PlaybookEntry> entries,
        IReadOnlyList<GroupSessionHistory> group, Dictionary<Guid, Person> people, Dictionary<Guid, IReadOnlySet<ConsentScope>> consents)
    {
        var position = group.Select((s, i) => (s.SessionId, i)).ToDictionary(p => p.SessionId, p => p.i);
        var current = position.GetValueOrDefault(sessionId, int.MaxValue);
        var inMeeting = identity.PersonIds.Values.ToHashSet();
        var latest = all
            .Select(c => (Check: c, Position: position.GetValueOrDefault(c.Suggestion.Check.SessionId, int.MaxValue)))
            .Where(c => c.Position < current && (c.Check.Suggestion.Check.PersonId is not { } id || inMeeting.Contains(id)))
            .OrderBy(c => c.Position)
            .GroupBy(c => (c.Check.Suggestion.Check.EntryId, c.Check.Suggestion.Check.PersonId))
            .Select(g => g.Last().Check)
            .ToHashSet();
        var byId = entries.ToDictionary(e => e.Id, StringComparer.Ordinal);
        var shown = new List<CheckShown>();
        var hidden = 0;
        foreach (var item in all.Where(c => c.Changed || latest.Contains(c)))
        {
            var check = item.Suggestion.Check;
            string subject;
            if (check.PersonId is not { } personId)
            {
                subject = "team";
            }
            else if (people.TryGetValue(personId, out var person) && SuggestionConsent.AllowsAboutPerson(consents.GetValueOrDefault(personId)))
            {
                subject = person.DisplayName;
            }
            else
            {
                hidden++;
                continue;
            }

            var target = byId.GetValueOrDefault(check.EntryId) is { } entry && entry.Version == check.EntryVersion ? entry.SuccessCheck.Target : (double?)null;
            shown.Add(new CheckShown(check.EntryId, subject, item.Suggestion.HeldOn, item.Status, item.Outcome, target));
        }

        return (shown, hidden);
    }

    /// <summary>The match's subject as the coach reads it: the person's name, or "team".</summary>
    internal static string SubjectOf(PlaybookMatch match, IdentityOutcome identity) =>
        match.PersonId is { } id ? NameOf(id, identity) : "team";

    /// <summary>The match as the coach reads it in a note: entry id and its subject.</summary>
    internal static string Label(PlaybookMatch match, IdentityOutcome identity) => $"{match.Entry.Id} ({SubjectOf(match, identity)})";

    /// <summary>The participant of this meeting linked to the person; null if none is.</summary>
    internal static string? ParticipantOf(Guid personId, IdentityOutcome identity) =>
        identity.PersonIds.FirstOrDefault(p => p.Value == personId).Key;

    private static string NameOf(Guid personId, IdentityOutcome identity) =>
        ParticipantOf(personId, identity) is { } participant ? identity.PersonNames.GetValueOrDefault(participant, "?") : "?";
}
