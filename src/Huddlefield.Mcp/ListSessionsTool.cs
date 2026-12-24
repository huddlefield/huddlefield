using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Huddlefield.Store;
using ModelContextProtocol.Protocol;

namespace Huddlefield.Mcp;

/// <summary>
/// <c>list_sessions</c> (ADR 0013): the team's stored meetings as opaque ids, dates and completed lenses. It returns
/// nothing about people, so it needs no consent check; the person-bearing tools check consent per call.
/// </summary>
internal static class ListSessionsTool
{
    public const string Name = "list_sessions";

    /// <summary>More than this many sessions are counted in <c>not_shown</c>, not listed.</summary>
    public const int MaxSessions = 100;

    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal) { "from", "to" };

    public static Tool Definition { get; } = new()
    {
        Name = Name,
        Title = "List stored meetings",
        Description =
            "Lists this team's stored meetings (sessions), newest first: each session's opaque id, the date it was held "
            + "(held_on) and the lenses whose analysis completed for it (an empty list means no lens completed: not run, "
            + "skipped for length or consent, or inconclusive). It doesn't say whether a meeting's numbers can be shown; "
            + "get_session_metrics does. Use it to find session ids for the other Huddlefield "
            + "tools, or to see which meetings fall in a date range. Returns at most 100 sessions; total and not_shown count "
            + "the rest, so narrow the dates to see older ones. "
            + "When not to use it: to find a person or a meeting by name, title or file name (it can't, and it never returns "
            + "names, file names or people); or for metrics, findings or transcript text, which it doesn't return.",
        InputSchema = ToolSchemas.Input(new JsonObject
        {
            ["from"] = ToolSchemas.Date("Earliest meeting date to include (yyyy-mm-dd). Leave out for no lower bound."),
            ["to"] = ToolSchemas.Date("Latest meeting date to include (yyyy-mm-dd). Leave out for no upper bound."),
        }),
        Annotations = ToolSchemas.ReadOnly,
    };

    public static async Task<CallToolResult> CallAsync(
        WorkspaceReader reader, IDictionary<string, JsonElement>? arguments, CancellationToken cancellationToken)
    {
        // Every argument is checked before the store is opened, and no message repeats what was sent.
        var known = Arguments.Only(arguments, Allowed, "list_sessions takes only the arguments from and to.");
        var from = Arguments.Date(known, "from");
        var to = Arguments.Date(known, "to");
        Arguments.DateOrder(from, to);

        var list = await reader.ReadAsync(
            (database, workspace) => SessionCatalog.ListAsync(database, workspace, from, to, MaxSessions, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        var sessions = new JsonArray();
        foreach (var session in list.Sessions)
        {
            sessions.Add(new JsonObject
            {
                ["id"] = session.Id.ToString("D"),
                ["held_on"] = session.HeldOn.ToString(Arguments.DateFormat, CultureInfo.InvariantCulture),
                ["lenses"] = new JsonArray([.. session.CompletedLenses.Select(l => (JsonNode)JsonValue.Create(l))]),
            });
        }

        return ToolResults.Success(new JsonObject
        {
            ["sessions"] = sessions,
            ["total"] = list.Total,
            ["not_shown"] = list.Total - list.Sessions.Count,
        });
    }
}
