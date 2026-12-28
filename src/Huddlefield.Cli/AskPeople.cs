using System.Text.Json;
using Huddlefield.Core;
using Huddlefield.Privacy;
using Huddlefield.Store;

namespace Huddlefield.Cli;

/// <summary>
/// The workspace's people for one question of <c>huddlefield ask</c>, on the coach's machine only: the rules that turn names
/// into pseudonyms and back, and a state that differs once anyone's name, label, pseudonym or consent record does.
/// </summary>
internal sealed class AskPeople
{
    private readonly string _state;

    private AskPeople(QuestionNames names, string? note, string state)
    {
        Names = names;
        Note = note;
        _state = state;
    }

    public QuestionNames Names { get; }

    /// <summary>Whose meetings <c>ask</c> withholds and why, for the coach's screen (it holds names); null when nobody's.</summary>
    public string? Note { get; }

    public bool SameAs(AskPeople other) => string.Equals(_state, other._state, StringComparison.Ordinal);

    /// <summary>The people as stored now, or null when they can't be read (then nothing may be sent).</summary>
    public static async Task<AskPeople?> ReadAsync(string databasePath, string team, CancellationToken cancellationToken)
    {
        try
        {
            await using var database = await StoreDatabase.OpenReadOnlyAsync(databasePath, cancellationToken).ConfigureAwait(false);
            if (await WorkspaceStore.FindAsync(database, team, cancellationToken).ConfigureAwait(false) is not { } workspace)
            {
                return null;
            }

            var people = await PersonStore.ListAsync(database, workspace, cancellationToken).ConfigureAwait(false);
            var consent = await ConsentStore.CurrentAsync(database, workspace, cancellationToken).ConfigureAwait(false);

            // Consent records are never edited, so the newest one's id stands for all it says.
            var state = people
                .OrderBy(p => p.Id)
                .Select(p => new { p.Id, p.Pseudonym, p.DisplayName, p.Aliases, Consent = consent.TryGetValue(p.Id, out var record) ? record.Id : (Guid?)null });
            return new AskPeople(new QuestionNames(people), NoteFor(people, consent), JsonSerializer.Serialize(new { Workspace = workspace.Id, People = state }));
        }
        catch (Exception ex) when (ex is StoreUnavailableException or InvalidOperationException || StoreAccess.IsStoreError(ex))
        {
            // InvalidOperationException: QuestionNames can't fold accents on this machine (no ICU).
            return null;
        }
    }

    private static string? NoteFor(IReadOnlyList<Person> people, IReadOnlyDictionary<Guid, ConsentRecord> consent)
    {
        // New consent doesn't bring a withdrawn person's earlier meetings back: their numbers were deleted.
        var withdrawn = people.Where(p => consent.GetValueOrDefault(p.Id)?.Method == ConsentMethod.Withdrawal).ToList();
        var notCovered = people.Except(withdrawn).Where(p => !consent.TryGetValue(p.Id, out var record)
            || !record.Scopes.Contains(ConsentScope.Group)
            || !ConsentFormVersion.Covers(record.TemplateVersion, ConsentFormVersion.FirstCoveringAsk)).ToList();
        var lines = new List<string>();
        if (notCovered.Count > 0)
        {
            lines.Add($"Note: withheld from ask: the speaking numbers of any meeting with {Describe(notCovered)}, and lens results that name them. "
                + $"It needs their group consent on form v{ConsentFormVersion.FirstCoveringAsk} or later (see: huddlefield consent list).");
        }

        if (withdrawn.Count > 0)
        {
            lines.Add($"Note: withheld from ask for good: the speaking numbers of earlier meetings with {Describe(withdrawn)}, who withdrew.");
        }

        return lines.Count == 0 ? null : string.Join(Environment.NewLine, lines);
    }

    private static string Describe(IEnumerable<Person> people) => string.Join(", ", people.Select(WorkspaceAccess.Describe));
}
