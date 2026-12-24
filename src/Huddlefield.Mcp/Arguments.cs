using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Huddlefield.Mcp;

/// <summary>
/// Checks tool arguments before the store is opened (ADR 0013). Every failure is <c>invalid_input</c> with a fixed
/// text: no message repeats what was sent, so a name passed as an argument is never echoed back to the model.
/// </summary>
internal static partial class Arguments
{
    public const string DateFormat = "yyyy-MM-dd";

    /// <summary>The arguments by name; any name not in <paramref name="allowed"/> fails with <paramref name="unknownMessage"/>.</summary>
    public static IReadOnlyDictionary<string, JsonElement> Only(
        IDictionary<string, JsonElement>? arguments, IReadOnlySet<string> allowed, string unknownMessage)
    {
        var known = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (key, value) in arguments ?? new Dictionary<string, JsonElement>())
        {
            if (!allowed.Contains(key))
            {
                throw ToolFailure.InvalidInput(unknownMessage);
            }

            known[key] = value;
        }

        return known;
    }

    /// <summary>Whether an optional argument was given: present and not JSON null (models often send null for "none").</summary>
    public static bool Given(IReadOnlyDictionary<string, JsonElement> arguments, string name) =>
        arguments.TryGetValue(name, out var value) && value.ValueKind != JsonValueKind.Null;

    /// <summary>A date written yyyy-mm-dd; null when absent or JSON null.</summary>
    public static DateOnly? Date(IReadOnlyDictionary<string, JsonElement> arguments, string name)
    {
        if (!arguments.TryGetValue(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String
            && DateOnly.TryParseExact(value.GetString(), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw ToolFailure.InvalidInput($"{name} must be a date written yyyy-mm-dd, e.g. 2026-10-31.");
    }

    /// <summary>Fails unless <paramref name="from"/> is on or before <paramref name="to"/> (either may be open).</summary>
    public static void DateOrder(DateOnly? from, DateOnly? to)
    {
        if (from > to)
        {
            throw ToolFailure.InvalidInput("from must not be after to.");
        }
    }

    /// <summary>A session id as <c>list_sessions</c> returns it.</summary>
    public static Guid SessionId(IReadOnlyDictionary<string, JsonElement> arguments, string name) =>
        arguments.TryGetValue(name, out var value) && TryParseSessionId(value, out var id)
            ? id
            : throw ToolFailure.InvalidInput($"{name} must be a session id as list_sessions returns it.");

    /// <summary>The one rule for a session id as <c>list_sessions</c> returns it (tools and the debrief prompt).</summary>
    public static bool TryParseSessionId(JsonElement value, out Guid id)
    {
        id = Guid.Empty;
        return value.ValueKind == JsonValueKind.String && Guid.TryParseExact(value.GetString(), "D", out id);
    }

    /// <summary>
    /// A workspace pseudonym such as P3, as its number. Anything else, a name in particular, fails before any lookup.
    /// </summary>
    public static int Pseudonym(IReadOnlyDictionary<string, JsonElement> arguments, string name) =>
        arguments.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String
        && PseudonymPattern().Match(value.GetString()!) is { Success: true } match
            ? int.Parse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture)
            : throw ToolFailure.InvalidInput(
                $"{name} must be a pseudonym such as P3. Tools never take names; the coach maps pseudonyms to people in the huddlefield CLI.");

    /// <summary>One of <paramref name="choices"/>, matched exactly.</summary>
    public static string Choice(IReadOnlyDictionary<string, JsonElement> arguments, string name, IReadOnlyList<string> choices) =>
        arguments.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String
        && choices.FirstOrDefault(c => string.Equals(c, value.GetString(), StringComparison.Ordinal)) is { } choice
            ? choice
            : throw ToolFailure.InvalidInput($"{name} must be one of: {string.Join(", ", choices)}.");

    // Up to nine digits keeps the number inside an int; pseudonym numbers start at 1. \z, not $, which in .NET also
    // matches before a final newline (the JSON schema in ToolSchemas.Pseudonym uses $, which ECMAScript reads strictly).
    [GeneratedRegex(@"^P([1-9][0-9]{0,8})\z", RegexOptions.CultureInvariant)]
    private static partial Regex PseudonymPattern();
}
