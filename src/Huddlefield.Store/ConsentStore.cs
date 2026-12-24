using System.Globalization;
using Huddlefield.Core;
using Microsoft.Data.Sqlite;

namespace Huddlefield.Store;

/// <summary>
/// Reads and writes <c>consent</c> and <c>consent_scope</c> (migration 0002). Append-only: records are never updated,
/// and the newest by <c>recorded_at</c> is a person's current consent (rule 5, architecture.md Consent).
/// </summary>
public static class ConsentStore
{
    // recorded_at increases strictly per person (AddAsync), except where a merge combined two histories; there the id
    // breaks a tie, so "newest" is always one record.
    private const string SelectRecords =
        "SELECT id, person_id, method, given_on, recorded_at, recorded_by, template_version, file_sha256, file_name, statement "
        + "FROM consent WHERE workspace_id = $workspace AND ($person IS NULL OR person_id = $person) ORDER BY recorded_at, id";

    private const string SelectScopes =
        "SELECT consent_scope.consent_id, consent_scope.scope FROM consent_scope "
        + "JOIN consent ON consent.id = consent_scope.consent_id "
        + "WHERE consent.workspace_id = $workspace AND ($person IS NULL OR consent.person_id = $person)";

    /// <summary>Adds a record for <paramref name="person"/> and returns it.</summary>
    /// <exception cref="ArgumentException">The record breaks a rule of its method: a withdrawal has scopes, a
    /// consent has none, a signed form lacks its template, hash or file name, verbal consent lacks its statement, a
    /// coach attestation lacks its source, or nobody is named as recording it.</exception>
    public static async Task<ConsentRecord> AddAsync(
        StoreDatabase database, Workspace workspace, Person person, NewConsent consent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(consent);
        Validate(consent);

        Guid id;
        using (var transaction = await SqlCommands.BeginAsync(database, cancellationToken).ConfigureAwait(false))
        {
            id = await InsertAsync(database, transaction, workspace.Id.ToString("D"), person.Id.ToString("D"), consent, cancellationToken)
                .ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return (await ReadAsync(database, workspace, person.Id, cancellationToken).ConfigureAwait(false)).Single(r => r.Id == id);
    }

    /// <summary>
    /// Records a withdrawal and, in the same transaction, deletes everything stored about the person: their
    /// per-session numbers, pair rows and findings about them. Session totals stay as anonymous team totals
    /// (architecture.md, Consent).
    /// </summary>
    /// <exception cref="ArgumentException">The record is not a valid withdrawal.</exception>
    public static async Task<(ConsentRecord Record, HistoryDeleted Deleted)> WithdrawAsync(
        StoreDatabase database, Workspace workspace, Person person, NewConsent withdrawal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(withdrawal);
        if (withdrawal.Method != ConsentMethod.Withdrawal)
        {
            throw new ArgumentException("WithdrawAsync records withdrawals only.", nameof(withdrawal));
        }

        Validate(withdrawal);
        var workspaceId = workspace.Id.ToString("D");
        var personId = person.Id.ToString("D");
        Guid id;
        HistoryDeleted deleted;
        using (var transaction = await SqlCommands.BeginAsync(database, cancellationToken).ConfigureAwait(false))
        {
            id = await InsertAsync(database, transaction, workspaceId, personId, withdrawal, cancellationToken).ConfigureAwait(false);
            deleted = await ResultStore.DeletePersonHistoryAsync(database, transaction, workspaceId, personId, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        var record = (await ReadAsync(database, workspace, person.Id, cancellationToken).ConfigureAwait(false)).Single(r => r.Id == id);
        return (record, deleted);
    }

    /// <summary>
    /// Records <paramref name="attestation"/> for each of <paramref name="people"/> whose own choice doesn't win
    /// (<see cref="ConsentAttestation"/>, ADR 0008). The check and the writes share one transaction, so a withdrawal
    /// recorded meanwhile is never overwritten. Returns one outcome per person, in the order given.
    /// </summary>
    /// <exception cref="ArgumentException">The attestation is not a valid coach-attested record.</exception>
    public static async Task<IReadOnlyList<AttestationOutcome>> AttestAsync(
        StoreDatabase database, Workspace workspace, IReadOnlyList<Person> people, NewConsent attestation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(people);
        ArgumentNullException.ThrowIfNull(attestation);
        if (attestation.Method != ConsentMethod.CoachAttested)
        {
            throw new ArgumentException("An attestation must be a coach-attested record.", nameof(attestation));
        }

        Validate(attestation);
        var workspaceId = workspace.Id.ToString("D");
        var outcomes = new List<AttestationOutcome>(people.Count);
        using (var transaction = await SqlCommands.BeginAsync(database, cancellationToken).ConfigureAwait(false))
        {
            foreach (var person in people)
            {
                var personId = person.Id.ToString("D");
                var current = await NewestMethodAsync(database, transaction, workspaceId, personId, cancellationToken).ConfigureAwait(false);
                var skip = ConsentAttestation.SkipReason(current);
                if (skip is null)
                {
                    await InsertAsync(database, transaction, workspaceId, personId, attestation, cancellationToken).ConfigureAwait(false);
                }

                outcomes.Add(new AttestationOutcome(person, skip, skip is null && current == ConsentMethod.CoachAttested));
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return outcomes;
    }

    /// <summary>Each person's newest record, by person id. People without any record are absent.</summary>
    public static async Task<IReadOnlyDictionary<Guid, ConsentRecord>> CurrentAsync(
        StoreDatabase database, Workspace workspace, CancellationToken cancellationToken)
    {
        var records = await ReadAsync(database, workspace, null, cancellationToken).ConfigureAwait(false);
        return records.GroupBy(r => r.PersonId).ToDictionary(g => g.Key, g => g.Last());
    }

    /// <summary>All of a person's records, oldest first.</summary>
    internal static Task<IReadOnlyList<ConsentRecord>> HistoryAsync(
        StoreDatabase database, Workspace workspace, Person person, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(person);
        return ReadAsync(database, workspace, person.Id, cancellationToken);
    }

    // Reads every method in order and keeps the last: portable SQL (no LIMIT/TOP), and few records per person.
    internal static async Task<ConsentMethod?> NewestMethodAsync(
        StoreDatabase database, SqliteTransaction transaction, string workspaceId, string personId, CancellationToken cancellationToken)
    {
        using var command = SqlCommands.Create(database, transaction,
            "SELECT method FROM consent WHERE workspace_id = $workspace AND person_id = $person ORDER BY recorded_at, id",
            ("$workspace", workspaceId), ("$person", personId));
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        ConsentMethod? newest = null;
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            newest = ParseMethod(reader.GetString(0));
        }

        return newest;
    }

    // The scopes of the person's newest record; empty with no record or a withdrawal (which grants none).
    internal static async Task<IReadOnlySet<ConsentScope>> NewestScopesAsync(
        StoreDatabase database, SqliteTransaction transaction, string workspaceId, string personId, CancellationToken cancellationToken)
    {
        string? newest = null;
        using (var command = SqlCommands.Create(database, transaction,
            "SELECT id FROM consent WHERE workspace_id = $workspace AND person_id = $person ORDER BY recorded_at, id",
            ("$workspace", workspaceId), ("$person", personId)))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                newest = reader.GetString(0);
            }
        }

        var scopes = new HashSet<ConsentScope>();
        if (newest is null)
        {
            return scopes;
        }

        using (var command = SqlCommands.Create(database, transaction,
            "SELECT scope FROM consent_scope WHERE consent_id = $id", ("$id", newest)))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                scopes.Add(ParseScope(reader.GetString(0)));
            }
        }

        return scopes;
    }

    private static async Task<Guid> InsertAsync(
        StoreDatabase database, SqliteTransaction transaction, string workspaceId, string personId, NewConsent consent,
        CancellationToken cancellationToken)
    {
        // Records order by recorded_at, so two added within one clock tick must still differ.
        var recordedAt = DateTimeOffset.UtcNow;
        using (var latest = SqlCommands.Create(database, transaction,
            "SELECT MAX(recorded_at) FROM consent WHERE workspace_id = $workspace AND person_id = $person",
            ("$workspace", workspaceId), ("$person", personId)))
        {
            if (await latest.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is string text
                && SqlCommands.ParseTimestamp(text) is var previous && previous >= recordedAt)
            {
                recordedAt = previous.AddTicks(1);
            }
        }

        var id = Guid.NewGuid();
        using (var insert = SqlCommands.Create(database, transaction,
            "INSERT INTO consent (id, workspace_id, person_id, method, given_on, recorded_at, recorded_by, template_version, file_sha256, file_name, statement) "
            + "VALUES ($id, $workspace, $person, $method, $givenOn, $recordedAt, $recordedBy, $template, $sha, $file, $statement)",
            ("$id", id.ToString("D")), ("$workspace", workspaceId), ("$person", personId),
            ("$method", ConsentNames.Of(consent.Method)),
            ("$givenOn", SqlCommands.Date(consent.GivenOn)),
            ("$recordedAt", SqlCommands.Timestamp(recordedAt)), ("$recordedBy", consent.RecordedBy.Trim()),
            ("$template", consent.TemplateVersion), ("$sha", consent.FileSha256), ("$file", consent.FileName),
            ("$statement", consent.Statement)))
        {
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        foreach (var scope in consent.Scopes)
        {
            using var insertScope = SqlCommands.Create(database, transaction,
                "INSERT INTO consent_scope (consent_id, scope) VALUES ($id, $scope)",
                ("$id", id.ToString("D")), ("$scope", ConsentNames.Of(scope)));
            await insertScope.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        return id;
    }

    private static void Validate(NewConsent consent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(consent.RecordedBy, nameof(consent));
        var problem = consent.Method switch
        {
            ConsentMethod.Withdrawal when consent.Scopes.Count > 0 => "A withdrawal grants no scopes.",
            not ConsentMethod.Withdrawal when consent.Scopes.Count == 0 => "Consent must grant at least one scope; record a withdrawal instead.",
            ConsentMethod.SignedForm when string.IsNullOrWhiteSpace(consent.TemplateVersion)
                || string.IsNullOrWhiteSpace(consent.FileSha256) || string.IsNullOrWhiteSpace(consent.FileName) =>
                "A signed form needs its template version, file hash and file name.",
            ConsentMethod.Verbal when string.IsNullOrWhiteSpace(consent.Statement) => "Verbal consent needs a statement of what was said.",
            ConsentMethod.CoachAttested when string.IsNullOrWhiteSpace(consent.Statement) =>
                "A coach attestation needs its source, the agreement and its date, in the statement.",
            _ => null,
        };
        if (problem is not null)
        {
            throw new ArgumentException(problem, nameof(consent));
        }
    }

    private static async Task<IReadOnlyList<ConsentRecord>> ReadAsync(
        StoreDatabase database, Workspace workspace, Guid? personId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(workspace);
        var parameters = new (string, object?)[] { ("$workspace", workspace.Id.ToString("D")), ("$person", personId?.ToString("D")) };

        var scopes = new Dictionary<string, HashSet<ConsentScope>>(StringComparer.Ordinal);
        using (var command = SqlCommands.Create(database, null, SelectScopes, parameters))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var consentId = reader.GetString(0);
                if (!scopes.TryGetValue(consentId, out var set))
                {
                    scopes[consentId] = set = [];
                }

                set.Add(ParseScope(reader.GetString(1)));
            }
        }

        var records = new List<ConsentRecord>();
        using (var command = SqlCommands.Create(database, null, SelectRecords, parameters))
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = reader.GetString(0);
                records.Add(new ConsentRecord(
                    Guid.Parse(id),
                    Guid.Parse(reader.GetString(1)),
                    ParseMethod(reader.GetString(2)),
                    scopes.TryGetValue(id, out var set) ? set : [],
                    SqlCommands.ParseDate(reader.GetString(3)),
                    SqlCommands.ParseTimestamp(reader.GetString(4)),
                    reader.GetString(5),
                    SqlCommands.NullableString(reader, 6),
                    SqlCommands.NullableString(reader, 7),
                    SqlCommands.NullableString(reader, 8),
                    SqlCommands.NullableString(reader, 9)));
            }
        }

        return records;
    }

    private static ConsentScope ParseScope(string name) =>
        ConsentNames.TryParseScope(name, out var scope) ? scope : throw new InvalidDataException($"Unknown consent scope '{name}' in the store.");

    private static ConsentMethod ParseMethod(string name) =>
        ConsentNames.TryParseMethod(name, out var method) ? method : throw new InvalidDataException($"Unknown consent method '{name}' in the store.");
}
