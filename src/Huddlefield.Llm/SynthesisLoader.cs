using System.Text.Json;

namespace Huddlefield.Llm;

/// <summary>
/// Reads the <c>synthesis/</c> folder (ADR 0010) into a <see cref="Core.SynthesisDefinition"/>: synthesis.json
/// (version, model_tier, effort), prompt.md and schema.json. Like a lens, it is checked at load, before any model call.
/// </summary>
public static class SynthesisLoader
{
    public const string ManifestFile = "synthesis.json";
    private static readonly string[] ObservationFields = ["text", "participants", "evidence", "pattern"];

    /// <exception cref="InvalidDataException">A file is missing or invalid; the message names the folder and why.</exception>
    public static Core.SynthesisDefinition Load(ModelCatalog models, string folder)
    {
        var contents = CallFolder.Load(models, folder, ManifestFile, "Synthesis", text => ParseSchema(text));
        return new Core.SynthesisDefinition(contents.Model, contents.Effort, contents.Prompt, contents.Schema, contents.Version);
    }

    /// <summary>
    /// The synthesis contract: a schema the validator supports, with an <c>observations</c> array (maxItems set) whose
    /// items require text (string with maxLength), participants and evidence (string arrays, evidence minItems ≥ 1) and
    /// pattern (string; empty for none). Checked at load and again when the call runs.
    /// </summary>
    internal static JsonElement ParseSchema(string schemaText) => CallFolder.ParseSchema(schemaText, "synthesis", Follows,
        "A synthesis schema needs a top-level 'observations' array with maxItems, whose items require text (string with " +
        "maxLength), participants (array of strings), evidence (array of strings, minItems at least 1) and pattern (string).");

    private static bool Follows(JsonElement schema)
    {
        var observations = CallFolder.Properties(schema) is { ValueKind: JsonValueKind.Object } properties
            && properties.TryGetProperty("observations", out var o) ? o : default;
        var items = observations.ValueKind == JsonValueKind.Object && observations.TryGetProperty("items", out var i) ? i : default;
        var fields = CallFolder.Properties(items);
        var required = CallFolder.Required(items);
        return CallFolder.IsType(observations, "array") && observations.TryGetProperty("maxItems", out _)
            && fields.ValueKind == JsonValueKind.Object
            && ObservationFields.All(required.Contains)
            && fields.TryGetProperty("text", out var text) && CallFolder.IsType(text, "string") && text.TryGetProperty("maxLength", out _)
            && fields.TryGetProperty("participants", out var participants) && CallFolder.IsStringArray(participants)
            && fields.TryGetProperty("evidence", out var evidence) && CallFolder.IsStringArray(evidence)
            && evidence.TryGetProperty("minItems", out var minItems) && minItems.TryGetInt32(out var min) && min >= 1
            && fields.TryGetProperty("pattern", out var pattern) && CallFolder.IsType(pattern, "string");
    }
}
