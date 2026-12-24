using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;

namespace Huddlefield.Mcp;

/// <summary>Pieces every tool definition shares: the read-only annotations and the argument schemas.</summary>
internal static class ToolSchemas
{
    /// <summary>Every Huddlefield tool only reads its own store (ADR 0013).</summary>
    public static ToolAnnotations ReadOnly => new()
    {
        ReadOnlyHint = true,
        DestructiveHint = false,
        IdempotentHint = true,
        OpenWorldHint = false,
    };

    /// <summary>An object schema with these properties, no others, and <paramref name="required"/> ones.</summary>
    public static JsonElement Input(JsonObject properties, params string[] required)
    {
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["additionalProperties"] = false,
        };
        if (required.Length > 0)
        {
            schema["required"] = new JsonArray([.. required.Select(r => (JsonNode)JsonValue.Create(r))]);
        }

        return JsonSerializer.SerializeToElement(schema);
    }

    public static JsonObject Date(string description) => new()
    {
        ["type"] = "string",
        ["format"] = "date",
        ["description"] = description,
    };

    public static JsonObject Pseudonym(string description) => new()
    {
        ["type"] = "string",
        ["pattern"] = "^P[1-9][0-9]{0,8}$",
        ["description"] = description,
    };

    public static JsonObject SessionId(string description) => new()
    {
        ["type"] = "string",
        ["format"] = "uuid",
        ["description"] = description,
    };
}
