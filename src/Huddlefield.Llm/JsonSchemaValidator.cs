using System.Globalization;
using System.Text.Json;

namespace Huddlefield.Llm;

/// <summary>
/// Validates model output against a lens schema in code (rule 3). Supports only the JSON Schema subset the
/// lens-authoring skill allows, and rejects schemas that use anything else, so no keyword is silently ignored.
/// </summary>
/// <remarks>
/// Supported: <c>type</c> (one of object, array, string, integer, number, boolean), <c>properties</c>,
/// <c>required</c>, <c>additionalProperties: false</c> (mandatory on objects), <c>items</c> (mandatory on arrays),
/// <c>enum</c> (strings), <c>minItems</c>, <c>maxItems</c>, <c>minLength</c>, <c>maxLength</c>, <c>minimum</c>,
/// <c>maximum</c>, and the annotations <c>description</c> and <c>title</c>. Errors read
/// <c>$.path: reason</c> so they can go straight into the retry message.
/// </remarks>
internal static class JsonSchemaValidator
{
    private static readonly HashSet<string> Keywords =
    [
        "type", "properties", "required", "additionalProperties", "items", "enum",
        "minItems", "maxItems", "minLength", "maxLength", "minimum", "maximum", "description", "title",
    ];

    private static readonly HashSet<string> Types = ["object", "array", "string", "integer", "number", "boolean"];

    /// <summary>Throws <see cref="ArgumentException"/> listing every unsupported construct in the schema.</summary>
    public static void EnsureSupported(JsonElement schema)
    {
        var problems = new List<string>();
        CheckSchema(schema, "$", problems);
        if (problems.Count > 0)
        {
            throw new ArgumentException("Unsupported lens schema:\n" + string.Join("\n", problems), nameof(schema));
        }
    }

    /// <summary>Returns every violation of <paramref name="schema"/> in <paramref name="instance"/>; empty when valid.</summary>
    /// <remarks>Assumes <see cref="EnsureSupported"/> accepted the schema.</remarks>
    public static IReadOnlyList<string> Validate(JsonElement schema, JsonElement instance)
    {
        var errors = new List<string>();
        ValidateNode(schema, instance, "$", errors);
        return errors;
    }

    private static void CheckSchema(JsonElement schema, string path, List<string> problems)
    {
        if (schema.ValueKind != JsonValueKind.Object)
        {
            problems.Add($"{path}: a schema must be a JSON object");
            return;
        }

        foreach (var keyword in schema.EnumerateObject().Select(p => p.Name).Where(k => !Keywords.Contains(k)))
        {
            problems.Add($"{path}: keyword '{keyword}' is not supported");
        }

        if (!schema.TryGetProperty("type", out var type))
        {
            if (!schema.TryGetProperty("enum", out _))
            {
                problems.Add($"{path}: 'type' is required");
            }

            return;
        }

        if (type.ValueKind != JsonValueKind.String)
        {
            problems.Add($"{path}: 'type' must be a single type name");
            return;
        }

        switch (type.GetString())
        {
            case "object":
                CheckObjectSchema(schema, path, problems);
                break;
            case "array":
                if (schema.TryGetProperty("items", out var items))
                {
                    CheckSchema(items, path + ".items", problems);
                }
                else
                {
                    problems.Add($"{path}: arrays must define 'items'");
                }

                break;
            case var name when !Types.Contains(name!):
                problems.Add($"{path}: unknown type '{name}'");
                break;
        }
    }

    private static void CheckObjectSchema(JsonElement schema, string path, List<string> problems)
    {
        if (!schema.TryGetProperty("additionalProperties", out var additional) || additional.ValueKind != JsonValueKind.False)
        {
            problems.Add($"{path}: objects must set \"additionalProperties\": false");
        }

        var defined = new HashSet<string>(StringComparer.Ordinal);
        if (schema.TryGetProperty("properties", out var properties))
        {
            foreach (var property in properties.EnumerateObject())
            {
                defined.Add(property.Name);
                CheckSchema(property.Value, $"{path}.properties.{property.Name}", problems);
            }
        }

        foreach (var name in Required(schema).Where(n => !defined.Contains(n)))
        {
            problems.Add($"{path}: required property '{name}' is not defined in 'properties'");
        }
    }

    private static void ValidateNode(JsonElement schema, JsonElement instance, string path, List<string> errors)
    {
        if (schema.TryGetProperty("type", out var typeElement) && !HasType(instance, typeElement.GetString()!))
        {
            errors.Add($"{path}: expected {typeElement.GetString()}, found {Describe(instance)}");
            return;
        }

        if (schema.TryGetProperty("enum", out var allowed)
            && !allowed.EnumerateArray().Any(a => JsonElement.DeepEquals(a, instance)))
        {
            var options = string.Join(", ", allowed.EnumerateArray().Select(a => a.ToString()));
            errors.Add($"{path}: '{instance}' is not one of {options}");
        }

        switch (instance.ValueKind)
        {
            case JsonValueKind.Object:
                ValidateObject(schema, instance, path, errors);
                break;
            case JsonValueKind.Array:
                ValidateArray(schema, instance, path, errors);
                break;
            case JsonValueKind.String:
                var length = instance.GetString()!.Length;
                CheckBound(schema, "minLength", length, path, errors, (min, n) => n >= min, "at least {0} character(s), found {1}");
                CheckBound(schema, "maxLength", length, path, errors, (max, n) => n <= max, "at most {0} character(s), found {1}");
                break;
            case JsonValueKind.Number:
                if (!instance.TryGetDecimal(out var value))
                {
                    errors.Add($"{path}: number {instance.GetRawText()} is out of range");
                    break;
                }

                CheckBound(schema, "minimum", value, path, errors, (min, n) => n >= min, "a value of at least {0}, found {1}");
                CheckBound(schema, "maximum", value, path, errors, (max, n) => n <= max, "a value of at most {0}, found {1}");
                break;
        }
    }

    private static void ValidateObject(JsonElement schema, JsonElement instance, string path, List<string> errors)
    {
        schema.TryGetProperty("properties", out var properties);
        foreach (var name in Required(schema).Where(n => !instance.TryGetProperty(n, out _)))
        {
            errors.Add($"{path}: missing required property '{name}'");
        }

        foreach (var property in instance.EnumerateObject())
        {
            if (properties.ValueKind == JsonValueKind.Object && properties.TryGetProperty(property.Name, out var propertySchema))
            {
                ValidateNode(propertySchema, property.Value, $"{path}.{property.Name}", errors);
            }
            else
            {
                errors.Add($"{path}: property '{property.Name}' is not allowed");
            }
        }
    }

    private static void ValidateArray(JsonElement schema, JsonElement instance, string path, List<string> errors)
    {
        var count = instance.GetArrayLength();
        CheckBound(schema, "minItems", count, path, errors, (min, n) => n >= min, "at least {0} item(s), found {1}");
        CheckBound(schema, "maxItems", count, path, errors, (max, n) => n <= max, "at most {0} item(s), found {1}");

        if (schema.TryGetProperty("items", out var items))
        {
            var index = 0;
            foreach (var item in instance.EnumerateArray())
            {
                ValidateNode(items, item, $"{path}[{index++}]", errors);
            }
        }
    }

    private static void CheckBound(
        JsonElement schema, string keyword, decimal actual, string path, List<string> errors,
        Func<decimal, decimal, bool> holds, string expectation)
    {
        if (schema.TryGetProperty(keyword, out var bound) && !holds(bound.GetDecimal(), actual))
        {
            errors.Add($"{path}: expected " + string.Format(CultureInfo.InvariantCulture, expectation, bound.GetDecimal(), actual));
        }
    }

    private static IEnumerable<string> Required(JsonElement schema) =>
        schema.TryGetProperty("required", out var required)
            ? required.EnumerateArray().Select(r => r.GetString()!)
            : [];

    private static bool HasType(JsonElement instance, string type) => type switch
    {
        "object" => instance.ValueKind == JsonValueKind.Object,
        "array" => instance.ValueKind == JsonValueKind.Array,
        "string" => instance.ValueKind == JsonValueKind.String,
        "integer" => instance.ValueKind == JsonValueKind.Number && instance.TryGetDecimal(out var value) && value % 1 == 0,
        "number" => instance.ValueKind == JsonValueKind.Number,
        "boolean" => instance.ValueKind is JsonValueKind.True or JsonValueKind.False,
        _ => false,
    };

    private static string Describe(JsonElement instance) => instance.ValueKind switch
    {
        JsonValueKind.True or JsonValueKind.False => "boolean",
        _ => instance.ValueKind.ToString().ToLowerInvariant(),
    };
}
