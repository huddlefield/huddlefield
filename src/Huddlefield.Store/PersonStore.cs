using System.Globalization;
using Huddlefield.Core;
using Microsoft.Data.Sqlite;

namespace Huddlefield.Store;

/// <summary>
/// Reads and writes <c>person</c> and <c>person_alias</c> (migration 0001, ADR 0007). Pseudonyms come from the
/// workspace's <c>next_pseudonym</c>, which only grows, so a <c>P&lt;n&gt;</c> is never reused. Names and labels
/// are trimmed. Every write runs in one transaction.
/// </summary>
public static class PersonStore
{
    private const string AliasSource = "coach";

    /// <summary>The workspace's people with their aliases, in pseudonym order.</summary>
    public static async Task<IReadOnlyList<Person>> ListAsync(StoreDatabase database, Workspace workspace, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);

        var aliases = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        using (var command = SqlCommands.Create(database, null,
            "SELECT person_id, raw_label FROM person_alias WHERE workspace_id = $workspace ORDER BY created_at, raw_label",
            ("$workspace", workspace.Id.ToString("D"))))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var personId = reader.GetString(0);
                if (!aliases.TryGetValue(personId, out var labels))
                {
                    aliases[personId] = labels = [];
                }

                labels.Add(reader.GetString(1));
            }
        }

        var people = new List<Person>();
        using (var command = SqlCommands.Create(database, null,
            "SELECT id, pseudonym_number, display_name FROM person WHERE workspace_id = $workspace ORDER BY pseudonym_number",
            ("$workspace", workspace.Id.ToString("D"))))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = reader.GetString(0);
                people.Add(new Person(
                    Guid.Parse(id),
                    PseudonymText.Of(reader.GetInt64(1)),
                    reader.GetString(2),
                    aliases.TryGetValue(id, out var labels) ? labels : []));
            }
        }

        return people;
    }

    /// <summary>Creates a person with the next pseudonym and <paramref name="label"/> as their first alias.</summary>
    /// <exception cref="ArgumentException">The name or label is blank.</exception>
    /// <exception cref="AliasExistsException">The label already belongs to someone; nobody is created.</exception>
    public static async Task<Person> CreateAsync(
        StoreDatabase database, Workspace workspace, string displayName, string label, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        var workspaceId = workspace.Id.ToString("D");
        var personId = Guid.NewGuid();

        try
        {
            using var transaction = await SqlCommands.BeginAsync(database, cancellationToken).ConfigureAwait(false);
            long number;
            using (var next = SqlCommands.Create(database, transaction, "SELECT next_pseudonym FROM workspace WHERE id = $workspace", ("$workspace", workspaceId)))
            {
                number = (long)(await next.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidOperationException($"Workspace '{workspace.Name}' is not in the store."));
            }

            using (var bump = SqlCommands.Create(database, transaction,
                "UPDATE workspace SET next_pseudonym = $next WHERE id = $workspace", ("$next", number + 1), ("$workspace", workspaceId)))
            {
                await bump.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            using (var insert = SqlCommands.Create(database, transaction,
                "INSERT INTO person (id, workspace_id, display_name, pseudonym_number, created_at) VALUES ($id, $workspace, $name, $number, $createdAt)",
                ("$id", personId.ToString("D")), ("$workspace", workspaceId), ("$name", displayName.Trim()), ("$number", number), ("$createdAt", SqlCommands.Timestamp(DateTimeOffset.UtcNow))))
            {
                await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await InsertAliasAsync(database, transaction, workspaceId, personId, label.Trim(), cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SqliteException ex) when (ex.SqliteExtendedErrorCode == SqlCommands.UniqueConstraintFailed)
        {
            throw await AliasTakenAsync(database, workspace, label.Trim(), ex, cancellationToken).ConfigureAwait(false);
        }

        return await GetAsync(database, workspace, personId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Links <paramref name="label"/> to <paramref name="person"/> and returns the updated person.</summary>
    /// <exception cref="ArgumentException">The label is blank.</exception>
    /// <exception cref="AliasExistsException">The label already belongs to someone, possibly this person.</exception>
    public static async Task<Person> AddAliasAsync(
        StoreDatabase database, Workspace workspace, Person person, string label, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(person);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);

        try
        {
            using var transaction = await SqlCommands.BeginAsync(database, cancellationToken).ConfigureAwait(false);
            await InsertAliasAsync(database, transaction, workspace.Id.ToString("D"), person.Id, label.Trim(), cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SqliteException ex) when (ex.SqliteExtendedErrorCode == SqlCommands.UniqueConstraintFailed)
        {
            throw await AliasTakenAsync(database, workspace, label.Trim(), ex, cancellationToken).ConfigureAwait(false);
        }

        return await GetAsync(database, workspace, person.Id, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Merges two people into the one with the older (lower) pseudonym: the other's name, aliases, consent records and stored
    /// results move over (their histories combine, and the newest consent of either counts) and the other is deleted.
    /// Its pseudonym is retired, never reused.
    /// </summary>
    /// <exception cref="ArgumentException">Both are the same person.</exception>
    /// <exception cref="MergeConflictException">Either has withdrawn consent, or both appear in one stored session;
    /// nothing changes.</exception>
    public static async Task<Person> MergeAsync(
        StoreDatabase database, Workspace workspace, Person a, Person b, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.Id == b.Id)
        {
            throw new ArgumentException($"{a.Pseudonym} can't be merged with itself.", nameof(b));
        }

        var (keep, drop) = Number(a) < Number(b) ? (a, b) : (b, a);
        var workspaceId = workspace.Id.ToString("D");
        using (var transaction = await SqlCommands.BeginAsync(database, cancellationToken).ConfigureAwait(false))
        {
            // A merge combines consent histories and the newest record wins, so merging a person who withdrew could bring
            // consent back without anyone deciding it. Refuse until their current consent is recorded again.
            foreach (var person in new[] { keep, drop })
            {
                if (await ConsentStore.NewestMethodAsync(database, transaction, workspaceId, person.Id.ToString("D"), cancellationToken)
                    .ConfigureAwait(false) == ConsentMethod.Withdrawal)
                {
                    throw new MergeConflictException(
                        $"{person.Pseudonym} ({person.DisplayName}) has withdrawn consent, so merging could bring their consent back. "
                        + "Record their current consent first (consent new, record, verbal or attest), then merge.");
                }
            }

            // Stored results move too; this refuses (and the transaction rolls back) if both are in one session.
            await ResultStore.MovePersonAsync(database, transaction, workspaceId, keep.Id.ToString("D"), drop.Id.ToString("D"),
                $"{keep.Pseudonym} ({keep.DisplayName}) and {drop.Pseudonym} ({drop.DisplayName})", cancellationToken).ConfigureAwait(false);

            using (var move = SqlCommands.Create(database, transaction,
                "UPDATE person_alias SET person_id = $keep WHERE workspace_id = $workspace AND person_id = $drop",
                ("$keep", keep.Id.ToString("D")), ("$drop", drop.Id.ToString("D")), ("$workspace", workspaceId)))
            {
                await move.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            using (var moveConsent = SqlCommands.Create(database, transaction,
                "UPDATE consent SET person_id = $keep WHERE workspace_id = $workspace AND person_id = $drop",
                ("$keep", keep.Id.ToString("D")), ("$drop", drop.Id.ToString("D")), ("$workspace", workspaceId)))
            {
                await moveConsent.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            using (var delete = SqlCommands.Create(database, transaction,
                "DELETE FROM person WHERE workspace_id = $workspace AND id = $drop", ("$drop", drop.Id.ToString("D")), ("$workspace", workspaceId)))
            {
                await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            // The name goes with the row above. Keep it as a label, or redaction and the assistant would no longer know it as a
            // name (rule 2), unless someone still there has it.
            using (var keepName = SqlCommands.Create(database, transaction,
                "INSERT INTO person_alias (id, workspace_id, person_id, raw_label, source, created_at) "
                + "SELECT $id, $workspace, $keep, $name, $source, $createdAt "
                + "WHERE NOT EXISTS (SELECT 1 FROM person WHERE workspace_id = $workspace AND display_name = $name) "
                + "AND NOT EXISTS (SELECT 1 FROM person_alias WHERE workspace_id = $workspace AND raw_label = $name)",
                ("$id", Guid.NewGuid().ToString("D")), ("$workspace", workspaceId), ("$keep", keep.Id.ToString("D")),
                ("$name", drop.DisplayName), ("$source", AliasSource), ("$createdAt", SqlCommands.Timestamp(DateTimeOffset.UtcNow))))
            {
                await keepName.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return await GetAsync(database, workspace, keep.Id, cancellationToken).ConfigureAwait(false);
    }

    private static int Number(Person person) => int.Parse(person.Pseudonym.AsSpan(1), CultureInfo.InvariantCulture);

    private static async Task InsertAliasAsync(
        StoreDatabase database, SqliteTransaction transaction, string workspaceId, Guid personId, string label, CancellationToken cancellationToken)
    {
        using var insert = SqlCommands.Create(database, transaction,
            "INSERT INTO person_alias (id, workspace_id, person_id, raw_label, source, created_at) VALUES ($id, $workspace, $person, $label, $source, $createdAt)",
            ("$id", Guid.NewGuid().ToString("D")), ("$workspace", workspaceId), ("$person", personId.ToString("D")),
            ("$label", label), ("$source", AliasSource), ("$createdAt", SqlCommands.Timestamp(DateTimeOffset.UtcNow)));
        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<Person> GetAsync(StoreDatabase database, Workspace workspace, Guid personId, CancellationToken cancellationToken) =>
        (await ListAsync(database, workspace, cancellationToken).ConfigureAwait(false)).Single(p => p.Id == personId);

    private static async Task<AliasExistsException> AliasTakenAsync(
        StoreDatabase database, Workspace workspace, string label, SqliteException ex, CancellationToken cancellationToken)
    {
        var people = await ListAsync(database, workspace, cancellationToken).ConfigureAwait(false);
        var owner = people.FirstOrDefault(p => p.Aliases.Contains(label, StringComparer.Ordinal))
            ?? throw new InvalidOperationException("A unique constraint failed without a matching alias.", ex);
        return new AliasExistsException(label, owner, ex);
    }
}
