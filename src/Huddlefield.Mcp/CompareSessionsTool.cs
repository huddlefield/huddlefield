using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Huddlefield.Core;
using Huddlefield.Store;
using ModelContextProtocol.Protocol;

namespace Huddlefield.Mcp;

/// <summary>
/// <c>compare_sessions</c> (ADR 0013): one person's number across their stored meetings. A series reads a person's
/// sessions together, so it needs their <c>role_profile</c>; each meeting also needs <c>group</c> from everyone in it,
/// as <c>get_session_metrics</c> does. An unknown pseudonym and one without <c>role_profile</c> get the same answer.
/// </summary>
internal static class CompareSessionsTool
{
    public const string Name = "compare_sessions";

    /// <summary>More points than this are counted in <c>not_shown_limit</c>; the newest are kept.</summary>
    public const int MaxPoints = 100;

    public const string NotFoundMessage =
        "There is no one with that pseudonym whose consent covers comparing their meetings. "
        + "The coach can check people and consent in the huddlefield CLI.";

    private static readonly string[] Metrics =
    [
        "speaking_share", "speaking_share_vs_even", "word_share", "turns", "interruptions_given", "interruptions_received", "questions",
    ];

    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal) { "person", "metric", "from", "to" };

    public static Tool Definition { get; } = new()
    {
        Name = Name,
        Title = "One person's number across meetings",
        Description =
            "Returns one turn-taking number for one person, by pseudonym (P3), in each stored meeting they were in, oldest "
            + "first, to see how it changes over time. Metrics: speaking_share and word_share (0–1), speaking_share_vs_even "
            + "(speaking share divided by the even share 1 / people; 1 is even, null without timing), turns, "
            + "interruptions_given, interruptions_received, questions. Meetings someone in them no longer allows are left "
            + "out and counted in not_shown_consent; at most 100 points, the newest, and not_shown_limit counts the rest. "
            + "When not to use it: for one meeting (use get_session_metrics); to compare people with each other (call it "
            + "once per person, or use get_session_metrics); with a name (it takes pseudonyms only); or to judge a person: "
            + "the numbers describe turn-taking, not ability or personality.",
        InputSchema = ToolSchemas.Input(
            new JsonObject
            {
                ["person"] = ToolSchemas.Pseudonym("The person's workspace pseudonym, e.g. P3."),
                ["metric"] = new JsonObject
                {
                    ["type"] = "string",
                    ["enum"] = new JsonArray([.. Metrics.Select(m => (JsonNode)JsonValue.Create(m))]),
                    ["description"] = "Which number to compare.",
                },
                ["from"] = ToolSchemas.Date("Earliest meeting date to include (yyyy-mm-dd). Leave out for no lower bound."),
                ["to"] = ToolSchemas.Date("Latest meeting date to include (yyyy-mm-dd). Leave out for no upper bound."),
            },
            "person",
            "metric"),
        Annotations = ToolSchemas.ReadOnly,
    };

    public static async Task<CallToolResult> CallAsync(
        WorkspaceReader reader, IDictionary<string, JsonElement>? arguments, CancellationToken cancellationToken)
    {
        var known = Arguments.Only(arguments, Allowed, "compare_sessions takes only the arguments person, metric, from and to.");
        var number = Arguments.Pseudonym(known, "person");
        var metric = Arguments.Choice(known, "metric", Metrics);
        var from = Arguments.Date(known, "from");
        var to = Arguments.Date(known, "to");
        Arguments.DateOrder(from, to);

        var (series, consents) = await reader.ReadAsync(
            async (database, workspace) => (
                await MetricsCatalog.PersonSeriesAsync(database, workspace, number, from, to, cancellationToken).ConfigureAwait(false),
                await Consents.ReadAsync(database, workspace, reader.FirstForm, cancellationToken).ConfigureAwait(false)),
            cancellationToken).ConfigureAwait(false);

        // Unknown and not consenting are one answer, so a caller can't tell whether someone exists or what they chose.
        if (series is not { } found || !consents.Grants(found.PersonId, ConsentScope.RoleProfile))
        {
            throw new ToolFailure(new ToolError(ToolCategory.NotFound, false, NotFoundMessage));
        }

        var shown = found.Sessions.Where(consents.MayShow).ToList();
        var kept = shown.Skip(Math.Max(0, shown.Count - MaxPoints)).ToList();
        var points = new JsonArray();
        // Every session in the series has the person's row (PersonSeriesAsync selects them by it), and MayShow has
        // checked People is known, so Single and the ! below hold; reorder these only with that in mind.
        foreach (var session in kept)
        {
            var row = session.Rows.Single(r => r.PersonId == found.PersonId);
            points.Add(new JsonObject
            {
                ["session_id"] = session.Id.ToString("D"),
                ["held_on"] = session.HeldOn.ToString(Arguments.DateFormat, CultureInfo.InvariantCulture),
                ["value"] = Value(metric, row, session.People!.Value),
            });
        }

        return ToolResults.Success(new JsonObject
        {
            ["person"] = PseudonymText.Of(number),
            ["metric"] = metric,
            ["points"] = points,
            ["not_shown_consent"] = found.Sessions.Count - shown.Count,
            ["not_shown_limit"] = shown.Count - kept.Count,
        });
    }

    // speaking_share_vs_even is the share times the stored head count, as the playbook's trigger reads it.
    private static JsonNode? Value(string metric, MetricsRow row, int people) => metric switch
    {
        "speaking_share" => row.SpeakingShare,
        "speaking_share_vs_even" => row.SpeakingShare * people,
        "word_share" => row.WordShare,
        "turns" => row.Turns,
        "interruptions_given" => row.InterruptionsGiven,
        "interruptions_received" => row.InterruptionsReceived,
        "questions" => row.Questions,
        _ => throw new ArgumentOutOfRangeException(nameof(metric), metric, "Unknown metric."),
    };
}
