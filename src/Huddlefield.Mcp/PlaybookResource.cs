using System.Globalization;
using System.Text;
using Huddlefield.Core;

namespace Huddlefield.Mcp;

/// <summary>
/// <c>playbook://&lt;id&gt;</c> (M6 Step 4, ADR 0013): one reviewed playbook entry as a reference: when it applies,
/// its remedies and its success check. It names no meeting and no person. Suggestions about people come only from
/// <c>huddlefield analyze</c>, which matches triggers in code and checks consent (ADR 0012); the text says so.
/// </summary>
internal static class PlaybookResource
{
    public const string Scheme = "playbook://";

    public static string Uri(PlaybookEntry entry) => Scheme + entry.Id;

    public static string Description(PlaybookEntry entry) =>
        $"Playbook entry \"{entry.Name}\": when it applies, its remedies and how the next meeting is checked. "
        + "A reference for explaining a suggestion the coach got from huddlefield analyze; don't use it to make suggestions about a person.";

    public static string Render(PlaybookEntry entry)
    {
        var trigger = entry.Trigger;
        var text = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"# {entry.Name}\n\n")
            .Append(CultureInfo.InvariantCulture, $"Playbook entry `{entry.Id}`, version {entry.Version}. {entry.Description}\n\n")
            .Append(CultureInfo.InvariantCulture, $"Source: {entry.Framework}. {entry.Citation}\n\n")
            .Append("## When it applies\n\n")
            .Append(CultureInfo.InvariantCulture, $"Every condition holds in each of the latest {trigger.Sessions} meetings where all of them can be evaluated, the newest being the meeting just analysed")
            .Append(trigger.Person is null
                ? ". A group entry: it counts only patterns whose people all grant `group`.\n\n"
                : ", for one person. A person entry: it needs that person's `suggestions_about_me` and `role_profile`.\n\n");
        foreach (var condition in Conditions(trigger))
        {
            text.Append(CultureInfo.InvariantCulture, $"- {condition}\n");
        }

        text.Append("\n## Remedies\n\n");
        foreach (var remedy in entry.Remedies)
        {
            text.Append(CultureInfo.InvariantCulture, $"- `{remedy.Id}` ({Audience(remedy.Audience)}): {remedy.Action}\n");
        }

        return text
            .Append("\n## Success check\n\n")
            .Append(CultureInfo.InvariantCulture, $"{Check(entry.SuccessCheck)}\n\n")
            .Append("## Use\n\n")
            .Append("Only `huddlefield analyze` decides that this entry applies and suggests remedies: it matches the trigger in code ")
            .Append("and checks each person's consent. Use this text to explain such a suggestion, not to make one about a person.\n")
            .ToString();
    }

    private static IEnumerable<string> Conditions(PlaybookTrigger trigger)
    {
        foreach (var metric in trigger.Person?.Metrics ?? [])
        {
            yield return $"`{TriggerMetricNames.Of(metric.Metric)}` {Op(metric.Op)} {Number(metric.Value)}";
        }

        foreach (var code in trigger.Person?.LensCodes ?? [])
        {
            yield return $"share of the person's `{code.Lens}` acts coded `{code.Code}` {Op(code.Op)} {Number(code.Share)}, "
                + $"in meetings where they have at least {code.MinActs} coded acts";
        }

        foreach (var pattern in trigger.Group?.Patterns ?? [])
        {
            yield return $"pattern `{pattern.Detector}` found at least {pattern.MinCount} time{(pattern.MinCount == 1 ? "" : "s")}";
        }
    }

    private static string Check(SuccessCheck check)
    {
        var measure = check switch
        {
            { Metric: { } metric } => $"`{TriggerMetricNames.Of(metric)}`",
            { Lens: { } lens, Code: { } code } => $"the share of the person's `{lens}` acts coded `{code}`",
            { Pattern: { } pattern } => $"the count of pattern `{pattern}`",
            _ => "the trigger's measure",
        };
        var direction = check.Direction == CheckDirection.Increase ? "increase" : "decrease";
        var reach = check.Direction == CheckDirection.Increase ? "or more" : "or less";
        return $"In the next meeting, {measure} should {direction}; the check is met at {Number(check.Target)} {reach}.";
    }

    private static string Op(ConditionOp op) => op == ConditionOp.AtLeast ? "at least" : "at most";

    private static string Audience(RemedyAudience audience) => audience switch
    {
        RemedyAudience.Facilitator => "facilitator",
        RemedyAudience.Team => "team",
        RemedyAudience.Person => "person",
        _ => throw new ArgumentOutOfRangeException(nameof(audience), audience, "Unknown remedy audience."),
    };

    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
