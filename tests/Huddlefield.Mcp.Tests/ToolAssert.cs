using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;

namespace Huddlefield.Mcp.Tests;

/// <summary>Reading and checking tool results the way a client sees them.</summary>
internal static partial class ToolAssert
{
    /// <summary>
    /// The whole result as a client receives it, for "must not contain" checks. Session ids are masked: they are random
    /// hex, so a case-insensitive check for a name such as "Dee" would otherwise fail by chance.
    /// </summary>
    public static string Raw(CallToolResult result) => SessionId().Replace(JsonSerializer.Serialize(result), "<session-id>");

    [GeneratedRegex("[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}", RegexOptions.CultureInvariant)]
    private static partial Regex SessionId();

    public static JsonElement Body(CallToolResult result) => Assert.IsType<JsonElement>(result.StructuredContent);

    public static Dictionary<string, object?> Arguments(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!.ToDictionary(p => p.Key, p => (object?)p.Value);

    /// <summary>A structured error with this category and flag, the same JSON as text and as structured content.</summary>
    public static void Error(CallToolResult result, string category, bool retryable)
    {
        Assert.True(result.IsError);
        var body = Body(result);
        Assert.Equal(category, body.GetProperty("category").GetString());
        Assert.Equal(retryable, body.GetProperty("retryable").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("message").GetString()));
        Assert.Equal(body.GetRawText(), JsonDocument.Parse(Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text).RootElement.GetRawText());
    }
}
