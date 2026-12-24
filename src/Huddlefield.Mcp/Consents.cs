using System.Globalization;
using Huddlefield.Core;
using Huddlefield.Store;

namespace Huddlefield.Mcp;

/// <summary>
/// Each person's newest consent, read once per tool call (ADR 0013), so a scope narrowed after a session was stored
/// is respected on the next call.
/// </summary>
internal sealed class Consents(IReadOnlyDictionary<Guid, ConsentRecord> current)
{
    /// <summary>
    /// The first consent template that tells people their stored numbers and codes reach the coach's Claude app
    /// (M7 Step 0, ADR 0013). A record on an earlier template, or without one, grants nothing here; <c>analyze</c>
    /// still honours it.
    /// </summary>
    public const int FirstTemplateCoveringClaudeApp = 2;

    public static async Task<Consents> ReadAsync(StoreDatabase database, Workspace workspace, CancellationToken cancellationToken) =>
        new(await ConsentStore.CurrentAsync(database, workspace, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Whether the person's newest record grants <paramref name="scope"/> and was made on a template that covers the
    /// Claude app; no record, a withdrawal or an older template grants nothing.
    /// </summary>
    public bool Grants(Guid person, ConsentScope scope) =>
        current.TryGetValue(person, out var record)
        && CoversClaudeApp(record.TemplateVersion)
        && record.Scopes.Contains(scope);

    /// <summary>
    /// Whether a session's numbers may be shown: everyone counted in it is still stored
    /// (<see cref="SessionMetrics.Complete"/>) and grants <see cref="ConsentScope.Group"/>. Otherwise the whole session
    /// is withheld, because one hidden person's share is 100 % minus everyone else's.
    /// </summary>
    public bool MayShow(SessionMetrics session) =>
        session.Complete && session.Rows.All(r => Grants(r.PersonId, ConsentScope.Group));

    // "v2", "v3"…: the form named in a signed form, or the wording read out for verbal or attested consent. Strictly the
    // shape the CLI writes (no leading zero), so a hand-edited "v02" grants nothing.
    private static bool CoversClaudeApp(string? templateVersion) =>
        templateVersion is ['v', >= '1' and <= '9', ..]
        && int.TryParse(templateVersion.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
        && number >= FirstTemplateCoveringClaudeApp;
}
