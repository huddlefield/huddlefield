using System.Text.Json;
using Microsoft.Extensions.AI;

namespace Huddlefield.Llm;

/// <summary>
/// What every lens must satisfy (ADR 0005): a schema the validator supports whose findings carry the five
/// contract fields, and a supported effort. Checked when a lens is loaded and again when it runs.
/// </summary>
internal static class LensContract
{
    private static readonly string[] FindingFields = ["code", "participants", "evidence", "rationale", "confidence"];
    private static readonly string[] Confidences = ["low", "medium", "high"];

    public static JsonElement ParseSchema(string schemaText)
    {
        JsonElement schema;
        try
        {
            using var document = JsonDocument.Parse(schemaText);
            schema = document.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"The lens schema is not valid JSON: {ex.Message}", nameof(schemaText), ex);
        }

        JsonSchemaValidator.EnsureSupported(schema);

        // Schema validation then guarantees each finding has the contract's fields with the right types and at
        // least one evidence id, so ReadFindings cannot fail.
        var finding = schema.TryGetProperty("properties", out var properties)
            && properties.TryGetProperty("findings", out var findings)
            && IsType(findings, "array")
            && findings.TryGetProperty("items", out var items)
                ? items
                : default;
        var fields = finding.ValueKind == JsonValueKind.Object && finding.TryGetProperty("properties", out var p) ? p : default;
        var required = finding.ValueKind == JsonValueKind.Object && finding.TryGetProperty("required", out var r) && r.ValueKind == JsonValueKind.Array
            ? r.EnumerateArray().Select(e => e.GetString()).ToHashSet()
            : [];
        var follows =
            fields.ValueKind == JsonValueKind.Object
            && FindingFields.All(required.Contains)
            && fields.TryGetProperty("code", out var code) && IsType(code, "string")
            && code.TryGetProperty("enum", out var codes) && codes.ValueKind == JsonValueKind.Array && codes.GetArrayLength() > 0
            && codes.EnumerateArray().All(c => c.ValueKind == JsonValueKind.String)
            && fields.TryGetProperty("participants", out var participants) && IsStringArray(participants)
            && fields.TryGetProperty("evidence", out var evidence) && IsStringArray(evidence)
            && evidence.TryGetProperty("minItems", out var minItems) && minItems.TryGetInt32(out var min) && min >= 1
            && fields.TryGetProperty("rationale", out var rationale) && IsType(rationale, "string") && rationale.TryGetProperty("maxLength", out _)
            && fields.TryGetProperty("confidence", out var confidence) && IsType(confidence, "string")
            && confidence.TryGetProperty("enum", out var levels)
            && levels.EnumerateArray().All(l => Confidences.Contains(l.GetString()));
        if (!follows)
        {
            throw new ArgumentException(
                "A lens schema needs a top-level 'findings' array whose items require code (string enum), participants " +
                "(array of strings), evidence (array of strings, minItems at least 1), rationale (string with maxLength) and " +
                "confidence (string enum within low, medium, high).", nameof(schemaText));
        }

        return schema;
    }

    private static bool IsType(JsonElement schema, string type) =>
        schema.TryGetProperty("type", out var t) && t.GetString() == type;

    private static bool IsStringArray(JsonElement schema) =>
        IsType(schema, "array") && schema.TryGetProperty("items", out var items) && IsType(items, "string");

    /// <summary>The <c>code</c> enum of a schema that passed <see cref="ParseSchema"/>, which requires one: only these
    /// codes are ever stored, never free model text.</summary>
    public static IReadOnlyList<string> Codes(string schemaText)
    {
        using var document = JsonDocument.Parse(schemaText);
        var code = document.RootElement.GetProperty("properties").GetProperty("findings").GetProperty("items")
            .GetProperty("properties").GetProperty("code");
        return code.TryGetProperty("enum", out var values) ? [.. values.EnumerateArray().Select(v => v.GetString()!)] : [];
    }

    public static ReasoningEffort ParseEffort(string effort) => effort switch
    {
        "low" => ReasoningEffort.Low,
        "medium" => ReasoningEffort.Medium,
        "high" => ReasoningEffort.High,
        "xhigh" => ReasoningEffort.ExtraHigh,
        _ => throw new ArgumentException($"Unsupported lens effort '{effort}'; use low, medium, high or xhigh.", nameof(effort)),
    };
}
