using System.Text.Json;

namespace Huddlefield.Llm;

/// <summary>
/// Reads the <c>playbook/selection/</c> folder (ADR 0012) into a <see cref="Core.SelectionDefinition"/>: selection.json
/// (version, model_tier, effort), prompt.md and schema.json, checked at load, before any model call.
/// </summary>
public static class SelectionLoader
{
    public const string ManifestFile = "selection.json";

    /// <summary>The folder's name inside <c>playbook/</c>.</summary>
    public const string FolderName = "selection";

    private static readonly string[] AnswerFields = ["remedies", "explanation", "evidence"];

    /// <exception cref="InvalidDataException">A file is missing or invalid; the message names the folder and why.</exception>
    public static Core.SelectionDefinition Load(ModelCatalog models, string folder)
    {
        var contents = CallFolder.Load(models, folder, ManifestFile, "Remedy selection", text => ParseSchema(text));
        return new Core.SelectionDefinition(contents.Model, contents.Effort, contents.Prompt, contents.Schema, contents.Version);
    }

    /// <summary>
    /// The selection contract: a schema the validator supports that requires remedies (string array, maxItems set),
    /// explanation (string with maxLength) and evidence (string array, minItems ≥ 1). Checked at load and again when the
    /// call runs; code checks every id afterwards (<see cref="Core.RemedySelection.KeepSupported"/>).
    /// </summary>
    internal static JsonElement ParseSchema(string schemaText) => CallFolder.ParseSchema(schemaText, "remedy selection", Follows,
        "A remedy selection schema needs top-level required remedies (array of strings with maxItems), explanation (string " +
        "with maxLength) and evidence (array of strings, minItems at least 1).");

    private static bool Follows(JsonElement schema)
    {
        var fields = CallFolder.Properties(schema);
        return fields.ValueKind == JsonValueKind.Object
            && AnswerFields.All(CallFolder.Required(schema).Contains)
            && fields.TryGetProperty("remedies", out var remedies) && CallFolder.IsStringArray(remedies) && remedies.TryGetProperty("maxItems", out _)
            && fields.TryGetProperty("explanation", out var explanation) && CallFolder.IsType(explanation, "string")
            && explanation.TryGetProperty("maxLength", out _)
            && fields.TryGetProperty("evidence", out var evidence) && CallFolder.IsStringArray(evidence)
            && evidence.TryGetProperty("minItems", out var minItems) && minItems.TryGetInt32(out var min) && min >= 1;
    }
}
