using Huddlefield.Core;
using Huddlefield.Store;

namespace Huddlefield.Mcp;

/// <summary>
/// Each person's newest consent, read once per tool call (ADR 0013), so a scope narrowed after a session was stored
/// is respected on the next call.
/// </summary>
/// <param name="current">Person id → newest record.</param>
/// <param name="firstForm">The first consent form that describes this client (<see cref="ConsentFormVersion"/>). A record
/// on an earlier form, or without one, grants nothing here; <c>analyze</c> still honours it.</param>
internal sealed class Consents(IReadOnlyDictionary<Guid, ConsentRecord> current, int firstForm)
{
    public static async Task<Consents> ReadAsync(
        StoreDatabase database, Workspace workspace, int firstForm, CancellationToken cancellationToken) =>
        new(await ConsentStore.CurrentAsync(database, workspace, cancellationToken).ConfigureAwait(false), firstForm);

    /// <summary>
    /// Whether the person's newest record grants <paramref name="scope"/> and was made on a form that describes this
    /// client; no record, a withdrawal or an older form grants nothing.
    /// </summary>
    public bool Grants(Guid person, ConsentScope scope) =>
        current.TryGetValue(person, out var record)
        && ConsentFormVersion.Covers(record.TemplateVersion, firstForm)
        && record.Scopes.Contains(scope);

    /// <summary>
    /// Whether a session's numbers may be shown: everyone counted in it is still stored
    /// (<see cref="SessionMetrics.Complete"/>) and grants <see cref="ConsentScope.Group"/>. Otherwise the whole session
    /// is withheld, because one hidden person's share is 100 % minus everyone else's.
    /// </summary>
    public bool MayShow(SessionMetrics session) =>
        session.Complete && session.Rows.All(r => Grants(r.PersonId, ConsentScope.Group));
}
