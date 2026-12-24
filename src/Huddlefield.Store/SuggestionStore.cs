using System.Globalization;
using Huddlefield.Core;

namespace Huddlefield.Store;

/// <summary>
/// Reads and writes remedy suggestions (migration 0007, ADR 0012): ids, versions and a status, never the explanation or
/// any other text. Step 6 evaluates the open ones on the next stored session.
/// </summary>
public static class SuggestionStore
{
    /// <summary>
    /// Stores <paramref name="suggestion"/> in one transaction, replacing the open one this session already has for the
    /// same entry and subject (a <c>--suggest</c> re-run of the same file). Nothing is stored when, since the run started,
    /// someone it names has withdrawn or the target no longer grants <c>suggestions_about_me</c> and <c>role_profile</c>
    /// (as <see cref="ResultStore.SaveAsync"/>: a consent change must not be undone by a run that was in flight), or when
    /// this session's suggestion for the same entry and subject has already been checked (its outcome is kept).
    /// </summary>
    /// <exception cref="ArgumentException">It names no one, a person entry's target is not among the people it names, a
    /// person entry has pattern lenses, or a pattern lens id is empty or holds a space.</exception>
    public static async Task<SuggestionSaved> SaveAsync(
        StoreDatabase database, Workspace workspace, SuggestionToStore suggestion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(suggestion);
        if (suggestion.People.Count == 0 || (suggestion.PersonId is { } target && !suggestion.People.Contains(target)))
        {
            throw new ArgumentException("A suggestion names at least its cited speakers, and a person entry's target.", nameof(suggestion));
        }

        // Stored space-separated like remedies and evidence, so an id can't be empty or hold whitespace.
        if (suggestion.PatternLenses is { } lenses
            && (suggestion.PersonId is not null || lenses.Count == 0 || lenses.Any(l => string.IsNullOrEmpty(l) || l.Any(char.IsWhiteSpace))))
        {
            throw new ArgumentException("Pattern lenses are for a group entry: one lens id, without spaces, per pattern condition.", nameof(suggestion));
        }

        var workspaceId = workspace.Id.ToString("D");
        var sessionId = suggestion.SessionId.ToString("D");
        var personId = suggestion.PersonId?.ToString("D");
        var people = suggestion.People.Distinct().Select(p => p.ToString("D")).ToList();

        // Nothing is written before these checks, so an early return leaves the transaction to roll back on dispose.
        using var transaction = await SqlCommands.BeginAsync(database, cancellationToken).ConfigureAwait(false);
        foreach (var person in people)
        {
            // Everyone named spoke in a meeting that needed their group consent, and a group entry cites only patterns
            // whose people grant it (rule 5), so dropping group during the run counts like a withdrawal (M5 close).
            if (await ConsentStore.NewestMethodAsync(database, transaction, workspaceId, person, cancellationToken).ConfigureAwait(false)
                    == ConsentMethod.Withdrawal
                || !(await ConsentStore.NewestScopesAsync(database, transaction, workspaceId, person, cancellationToken).ConfigureAwait(false))
                    .Contains(ConsentScope.Group))
            {
                return SuggestionSaved.ConsentChanged;
            }
        }

        if (personId is not null)
        {
            var scopes = await ConsentStore.NewestScopesAsync(database, transaction, workspaceId, personId, cancellationToken).ConfigureAwait(false);
            if (!SuggestionConsent.AllowsAboutPerson(scopes))
            {
                return SuggestionSaved.ConsentChanged;
            }
        }

        // "person_id IS $person" also matches the group entry's NULL subject. SQLite-only: it is SQLite's spelling of the
        // standard IS NOT DISTINCT FROM, which SQLite lacks (Store CLAUDE.md asks that such uses be noted).
        (string, object?)[] same = [("$workspace", workspaceId), ("$session", sessionId), ("$entry", suggestion.EntryId), ("$person", personId)];
        using (var command = SqlCommands.Create(database, transaction, CheckedSql, same))
        {
            if (Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture) > 0)
            {
                return SuggestionSaved.AlreadyChecked;
            }
        }

        await SqlCommands.ExecuteAsync(database, transaction,
            "DELETE FROM suggestion WHERE workspace_id = $workspace AND session_id = $session AND entry_id = $entry AND person_id IS $person",
            same, cancellationToken).ConfigureAwait(false);
        var id = Guid.NewGuid().ToString("D");
        await SqlCommands.ExecuteAsync(database, transaction,
            "INSERT INTO suggestion (id, session_id, workspace_id, person_id, entry_id, entry_version, remedies, evidence, selection_version, "
            + "model, answered_model, created_at, pattern_lenses) VALUES ($id, $session, $workspace, $person, $entry, $entryVersion, $remedies, "
            + "$evidence, $selectionVersion, $model, $answered, $createdAt, $patternLenses)",
            [("$id", id), ("$session", sessionId), ("$workspace", workspaceId), ("$person", personId), ("$entry", suggestion.EntryId),
             ("$entryVersion", suggestion.EntryVersion), ("$remedies", string.Join(' ', suggestion.RemedyIds)),
             ("$evidence", string.Join(' ', suggestion.Evidence)), ("$selectionVersion", suggestion.SelectionVersion),
             ("$model", suggestion.Model), ("$answered", suggestion.AnsweredModel), ("$createdAt", SqlCommands.Timestamp(DateTimeOffset.UtcNow)),
             ("$patternLenses", suggestion.PatternLenses is { } counted ? string.Join(' ', counted) : null)],
            cancellationToken).ConfigureAwait(false);
        foreach (var person in people)
        {
            await SqlCommands.ExecuteAsync(database, transaction,
                "INSERT INTO suggestion_participant (suggestion_id, workspace_id, person_id) VALUES ($suggestion, $workspace, $person)",
                [("$suggestion", id), ("$workspace", workspaceId), ("$person", person)], cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return SuggestionSaved.Stored;
    }

    // A checked suggestion (improved, unchanged or worse) for one session, entry and subject; "person_id IS $person" is the
    // SQLite-only null-equal comparison noted in SaveAsync.
    private const string CheckedSql =
        "SELECT COUNT(*) FROM suggestion WHERE workspace_id = $workspace AND session_id = $session AND entry_id = $entry "
        + "AND person_id IS $person AND status NOT IN ('open', 'closed')";

    /// <summary>
    /// Whether <paramref name="sessionId"/> already has a checked suggestion for the entry and subject (or the group).
    /// <see cref="SaveAsync"/> never replaces one, so a selection call for it would be paid for nothing (M5 close).
    /// </summary>
    public static async Task<bool> IsCheckedAsync(
        StoreDatabase database, Workspace workspace, Guid sessionId, string entryId, Guid? personId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(entryId);
        using var command = SqlCommands.Create(database, null, CheckedSql,
            ("$workspace", workspace.Id.ToString("D")), ("$session", sessionId.ToString("D")), ("$entry", entryId),
            ("$person", personId?.ToString("D")));
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture) > 0;
    }

    /// <summary>
    /// The meeting date of the open suggestion for the same entry (any version) and subject (or both the group) from a
    /// meeting other than <paramref name="exceptSession"/>, the earliest if there are several (a merge can join two);
    /// null if there is none. While one is open, the entry is not suggested again for that subject.
    /// </summary>
    public static async Task<DateOnly?> FindOpenAsync(
        StoreDatabase database, Workspace workspace, string entryId, Guid? personId, Guid exceptSession, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(entryId);
        // "person_id IS $person": SQLite-only null-equal comparison, as in SaveAsync.
        using var command = SqlCommands.Create(database, null,
            "SELECT session.held_on FROM suggestion "
            + "JOIN session ON session.workspace_id = suggestion.workspace_id AND session.id = suggestion.session_id "
            + "WHERE suggestion.workspace_id = $workspace AND suggestion.entry_id = $entry AND suggestion.person_id IS $person "
            + "AND suggestion.session_id <> $except AND suggestion.status = 'open' ORDER BY session.held_on, suggestion.id",
            ("$workspace", workspace.Id.ToString("D")), ("$entry", entryId), ("$person", personId?.ToString("D")),
            ("$except", exceptSession.ToString("D")));
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? SqlCommands.ParseDate(reader.GetString(0)) : null;
    }

    /// <summary>
    /// The workspace's suggestions that are not closed, open and checked alike: the look-back evaluates them again on
    /// every run (Step 6), so a re-run or deleted check session changes the outcome. Ordered by meeting date, entry, id.
    /// </summary>
    public static async Task<IReadOnlyList<StoredSuggestion>> ListUnclosedAsync(
        StoreDatabase database, Workspace workspace, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        using var command = SqlCommands.Create(database, null,
            "SELECT suggestion.id, suggestion.session_id, session.held_on, suggestion.person_id, suggestion.entry_id, suggestion.entry_version, "
            + "suggestion.status, suggestion.pattern_lenses FROM suggestion "
            + "JOIN session ON session.workspace_id = suggestion.workspace_id AND session.id = suggestion.session_id "
            + "WHERE suggestion.workspace_id = $workspace AND suggestion.status <> 'closed' "
            + "ORDER BY session.held_on, suggestion.entry_id, suggestion.id",
            ("$workspace", workspace.Id.ToString("D")));
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var suggestions = new List<StoredSuggestion>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            suggestions.Add(new StoredSuggestion(
                Guid.Parse(reader.GetString(0)),
                SqlCommands.ParseDate(reader.GetString(2)),
                new SuggestionToCheck(
                    Guid.Parse(reader.GetString(1)),
                    reader.IsDBNull(3) ? null : Guid.Parse(reader.GetString(3)),
                    reader.GetString(4),
                    reader.GetInt32(5),
                    SqlCommands.NullableString(reader, 7)?.Split(' ', StringSplitOptions.RemoveEmptyEntries)),
                ParseStatus(reader.GetString(6))));
        }

        return suggestions;
    }

    /// <summary>Sets the suggestion's status; false when the workspace has no such suggestion (deleted meanwhile).</summary>
    public static async Task<bool> SetStatusAsync(
        StoreDatabase database, Workspace workspace, Guid id, SuggestionStatus status, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        using var command = SqlCommands.Create(database, null,
            "UPDATE suggestion SET status = $status WHERE workspace_id = $workspace AND id = $id",
            ("$status", StatusCode(status)), ("$workspace", workspace.Id.ToString("D")), ("$id", id.ToString("D")));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    private static string StatusCode(SuggestionStatus status) => status switch
    {
        SuggestionStatus.Open => "open",
        SuggestionStatus.Improved => "improved",
        SuggestionStatus.Unchanged => "unchanged",
        SuggestionStatus.Worse => "worse",
        SuggestionStatus.Closed => "closed",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown suggestion status."),
    };

    private static SuggestionStatus ParseStatus(string code) => code switch
    {
        "open" => SuggestionStatus.Open,
        "improved" => SuggestionStatus.Improved,
        "unchanged" => SuggestionStatus.Unchanged,
        "worse" => SuggestionStatus.Worse,
        "closed" => SuggestionStatus.Closed,
        _ => throw new InvalidDataException($"Unknown suggestion status '{code}' in the store."),
    };
}
