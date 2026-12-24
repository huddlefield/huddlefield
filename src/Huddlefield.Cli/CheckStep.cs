using Huddlefield.Core;
using Huddlefield.Store;

namespace Huddlefield.Cli;

/// <summary>
/// The look-back in <c>analyze</c> (M5 Step 6, ADR 0012): before matching, evaluate every stored suggestion that is not
/// closed against the stored sessions (<see cref="SuggestionCheck"/>, in code, consent checked there) and store each status
/// that changed; the report's Suggestions section shows them (Step 7). A checked suggestion no longer blocks a new one for
/// its entry, so this runs first.
/// </summary>
internal static class CheckStep
{
    /// <param name="people">The workspace's people by id, for the target's history.</param>
    /// <param name="consents">Person id → the scopes of their current consent.</param>
    /// <param name="group">Every stored session of the team, oldest first.</param>
    /// <param name="trendOf">Reads a person's stored sessions, oldest first.</param>
    /// <param name="checkedSuggestions">Receives every suggestion that was not closed before this run, oldest first, with this
    /// run's evaluation, as each is done: a store error part way keeps the ones before it (and their stored changes).</param>
    public static async Task RunAsync(
        StoreDatabase database, Workspace workspace, IReadOnlyList<PlaybookEntry> entries, IReadOnlyCollection<LensDefinition> lenses,
        IReadOnlyDictionary<Guid, Person> people, IReadOnlyDictionary<Guid, IReadOnlySet<ConsentScope>> consents,
        IReadOnlyList<GroupSessionHistory> group, Func<Person, Task<IReadOnlyList<PersonSessionHistory>>> trendOf,
        ICollection<CheckedSuggestion> checkedSuggestions, CancellationToken cancellationToken)
    {
        var byId = entries.ToDictionary(e => e.Id, StringComparer.Ordinal);
        foreach (var suggestion in await SuggestionStore.ListUnclosedAsync(database, workspace, cancellationToken).ConfigureAwait(false))
        {
            var check = suggestion.Check;
            // Read a target's trend only with the consent the check needs (rule 5); SuggestionCheck checks it again and,
            // without it, still closes a suggestion whose entry changed (that reads no data).
            IReadOnlyList<PersonSessionHistory> target = check.PersonId is { } personId && people.TryGetValue(personId, out var person)
                && SuggestionConsent.AllowsAboutPerson(consents.GetValueOrDefault(personId))
                ? await trendOf(person).ConfigureAwait(false)
                : [];

            var outcome = SuggestionCheck.Evaluate(check, byId.GetValueOrDefault(check.EntryId), lenses, target, group, consents);
            var changed = outcome is not null && outcome.Status != suggestion.Status;
            if (changed && !await SuggestionStore.SetStatusAsync(database, workspace, suggestion.Id, outcome!.Status, cancellationToken).ConfigureAwait(false))
            {
                continue; // deleted meanwhile
            }

            checkedSuggestions.Add(new CheckedSuggestion(suggestion, outcome, changed));
        }
    }
}
