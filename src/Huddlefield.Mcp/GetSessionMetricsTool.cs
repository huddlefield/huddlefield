using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Huddlefield.Core;
using Huddlefield.Store;
using ModelContextProtocol.Protocol;

namespace Huddlefield.Mcp;

/// <summary>
/// <c>get_session_metrics</c> (ADR 0013): one meeting's turn-taking numbers by pseudonym. Shown only when everyone
/// counted in it is still stored and grants <c>group</c>; otherwise the whole session is withheld. Only people who
/// grant <c>role_profile</c> appear by pseudonym; the rest get labels that hold for this meeting only.
/// </summary>
internal static class GetSessionMetricsTool
{
    public const string Name = "get_session_metrics";

    public const string NotFoundMessage =
        "This team has no stored meeting with that id. Call list_sessions for the ids.";

    public const string WithheldMessage =
        "Someone counted in this meeting doesn't currently allow its numbers to be shared, so none are shown. "
        + "The coach can see the meeting in the huddlefield CLI report.";

    /// <summary>Label prefix for someone without <c>role_profile</c>; anon-1 in one meeting isn't anon-1 in another.</summary>
    public const string AnonymousPrefix = "anon-";

    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal) { "session_id" };

    public static Tool Definition { get; } = new()
    {
        Name = Name,
        Title = "Turn-taking numbers for one meeting",
        Description =
            "Returns one stored meeting's turn-taking numbers, computed in code, not by a model: for each person, by "
            + "pseudonym (P1, P2…), their speaking time and share, words and word share, turns, interruptions given and "
            + "received, and questions; plus the meeting's head count (people) and totals. Someone who hasn't agreed to "
            + "be followed across meetings is labelled anon-1, anon-2… instead, and those labels mean nothing outside "
            + "this one meeting: don't match them across meetings. Shares are 0–1 and null when "
            + "the transcript had no timing; the even share is 1 / people. Get the session_id from list_sessions. If "
            + "anyone in the meeting no longer allows it, the whole meeting is withheld (category consent). "
            + "When not to use it: for one person across several meetings (use compare_sessions); for what people did, "
            + "such as proposing or opposing (use the lens findings); to learn who a pseudonym is (no tool says; the "
            + "user, the coach, looks it up with huddlefield people list); or for transcript text, which no tool returns.",
        InputSchema = ToolSchemas.Input(
            new JsonObject { ["session_id"] = ToolSchemas.SessionId("The meeting's id from list_sessions.") },
            "session_id"),
        Annotations = ToolSchemas.ReadOnly,
    };

    public static async Task<CallToolResult> CallAsync(
        WorkspaceReader reader, IDictionary<string, JsonElement>? arguments, CancellationToken cancellationToken)
    {
        var known = Arguments.Only(arguments, Allowed, "get_session_metrics takes only the argument session_id.");
        var sessionId = Arguments.SessionId(known, "session_id");

        var (session, consents) = await reader.ReadAsync(
            async (database, workspace) => (
                await MetricsCatalog.ReadAsync(database, workspace, sessionId, cancellationToken).ConfigureAwait(false),
                await Consents.ReadAsync(database, workspace, reader.FirstForm, cancellationToken).ConfigureAwait(false)),
            cancellationToken).ConfigureAwait(false);

        if (session is null)
        {
            throw new ToolFailure(new ToolError(ToolCategory.NotFound, false, NotFoundMessage));
        }

        if (!consents.MayShow(session))
        {
            throw new ToolFailure(new ToolError(ToolCategory.Consent, false, WithheldMessage));
        }

        // A pseudonym is the same in every meeting, so showing it lets a caller line meetings up into a person's series,
        // which needs role_profile (as compare_sessions does). Everyone else gets a label for this meeting only, ordered
        // by their numbers, ties by a per-meeting key (AnonymousOrder), never by pseudonym, so the order can't link them.
        var linked = session.Rows.Where(r => consents.Grants(r.PersonId, ConsentScope.RoleProfile)).Select(r => (Label: r.Pseudonym, Row: r));
        var unlinked = session.Rows.Where(r => !consents.Grants(r.PersonId, ConsentScope.RoleProfile))
            .OrderByDescending(r => r.SpeakingSeconds).ThenByDescending(r => r.Words).ThenByDescending(r => r.Turns)
            .ThenBy(r => AnonymousOrder.Key(session.Id, r.PersonId), StringComparer.Ordinal)
            .Select((r, i) => (Label: AnonymousPrefix + (i + 1).ToString(CultureInfo.InvariantCulture), Row: r));
        var participants = new JsonArray();
        foreach (var (label, row) in linked.Concat(unlinked))
        {
            participants.Add(new JsonObject
            {
                ["person"] = label,
                ["speaking_seconds"] = row.SpeakingSeconds,
                ["speaking_share"] = row.SpeakingShare,
                ["words"] = row.Words,
                ["word_share"] = row.WordShare,
                ["turns"] = row.Turns,
                ["interruptions_given"] = row.InterruptionsGiven,
                ["interruptions_received"] = row.InterruptionsReceived,
                ["questions"] = row.Questions,
            });
        }

        return ToolResults.Success(new JsonObject
        {
            ["session_id"] = session.Id.ToString("D"),
            ["held_on"] = session.HeldOn.ToString(Arguments.DateFormat, CultureInfo.InvariantCulture),
            ["people"] = session.People,
            ["total_speaking_seconds"] = session.TotalSpeakingSeconds,
            ["total_words"] = session.TotalWords,
            ["participants"] = participants,
        });
    }
}
