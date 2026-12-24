using System.Text.Json;

namespace Huddlefield.Llm;

/// <summary>
/// Reads a folder that configures one kind of model call, like <c>synthesis/</c> and <c>playbook/selection/</c>: a
/// manifest (version, model_tier, effort), prompt.md and schema.json, checked at load, before any model call. The caller
/// checks the schema's own contract.
/// </summary>
internal static class CallFolder
{
    private const string PromptFile = "prompt.md";
    private const string SchemaFile = "schema.json";

    // Effort lists the values LensContract.ParseEffort accepts.
    private static readonly JsonElement ManifestSchema = JsonDocument.Parse("""
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["version", "model_tier", "effort"],
          "properties": {
            "version": { "type": "integer", "minimum": 1 },
            "model_tier": { "type": "string", "minLength": 1 },
            "effort": { "type": "string", "enum": ["low", "medium", "high", "xhigh"] }
          }
        }
        """).RootElement.Clone();

    /// <summary>What the folder holds.</summary>
    internal sealed record Contents(string Model, string Effort, string Prompt, string Schema, int Version);

    /// <param name="models">The model catalog the tier is looked up in.</param>
    /// <param name="folder">The folder.</param>
    /// <param name="manifestFile">The manifest's file name, e.g. synthesis.json.</param>
    /// <param name="kind">What the folder configures, starting each error message, e.g. "Synthesis".</param>
    /// <param name="checkSchema">Checks the schema text's contract; throws <see cref="ArgumentException"/> if it fails.</param>
    /// <exception cref="InvalidDataException">A file is missing or invalid; the message names the folder and why.</exception>
    internal static Contents Load(ModelCatalog models, string folder, string manifestFile, string kind, Action<string> checkSchema)
    {
        ArgumentNullException.ThrowIfNull(models);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        InvalidDataException Invalid(string reason) => new($"{kind} '{path}': {reason}.");
        string Read(string file)
        {
            var full = Path.Combine(path, file);
            return File.Exists(full) ? File.ReadAllText(full) : throw Invalid($"{file} not found");
        }

        if (!Directory.Exists(path))
        {
            throw Invalid("folder not found");
        }

        // Shape and types first, as LensLoader does, so a wrong value is a clean error, never a crash.
        var read = CheckedJson.Read(Read(manifestFile), ManifestSchema, manifestFile, "its schema");
        if (read.Problem is { } problem)
        {
            throw Invalid(problem);
        }

        var manifest = read.Value;

        // The schema accepts 1.0 as an integer; read it as a whole number or refuse it.
        if (!manifest.GetProperty("version").TryGetInt32(out var version))
        {
            throw Invalid($"{manifestFile}: version must be a whole number such as 2, written without a decimal point");
        }

        var tier = manifest.GetProperty("model_tier").GetString()!;
        var model = models.Find(tier) ?? throw Invalid($"{manifestFile}: model_tier '{tier}' is not in the model catalog ({models.Names})");
        var effort = manifest.GetProperty("effort").GetString()!;

        var prompt = Read(PromptFile);
        if (string.IsNullOrWhiteSpace(prompt))
        {
            throw Invalid($"{PromptFile} is empty");
        }

        var schema = Read(SchemaFile);
        try
        {
            checkSchema(schema);
        }
        catch (ArgumentException ex)
        {
            throw Invalid($"{SchemaFile}: {ex.Message}");
        }

        return new Contents(model.Id, effort, prompt, schema, version);
    }

    /// <summary>Parses a schema the validator supports and checks its contract with <paramref name="follows"/>.</summary>
    /// <param name="schemaText">The schema text.</param>
    /// <param name="kind">What it is the schema of, e.g. "synthesis".</param>
    /// <param name="follows">The contract; a keyword with the wrong kind of value (a throw) fails it too.</param>
    /// <param name="contract">The message when it fails.</param>
    /// <exception cref="ArgumentException">Not JSON, unsupported or not following the contract.</exception>
    internal static JsonElement ParseSchema(string schemaText, string kind, Func<JsonElement, bool> follows, string contract)
    {
        JsonElement schema;
        try
        {
            using var document = JsonDocument.Parse(schemaText);
            schema = document.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"The {kind} schema is not valid JSON: {ex.Message}", nameof(schemaText), ex);
        }

        JsonSchemaValidator.EnsureSupported(schema);
        bool ok;
        try
        {
            ok = follows(schema);
        }
        catch (InvalidOperationException)
        {
            ok = false;
        }

        return ok ? schema : throw new ArgumentException(contract, nameof(schemaText));
    }

    internal static bool IsType(JsonElement schema, string type) =>
        schema.ValueKind == JsonValueKind.Object && schema.TryGetProperty("type", out var t) && t.GetString() == type;

    internal static bool IsStringArray(JsonElement schema) =>
        IsType(schema, "array") && schema.TryGetProperty("items", out var items) && IsType(items, "string");

    /// <summary>The schema's <c>properties</c> object, or default when it has none.</summary>
    internal static JsonElement Properties(JsonElement schema) =>
        schema.ValueKind == JsonValueKind.Object && schema.TryGetProperty("properties", out var p) && p.ValueKind == JsonValueKind.Object ? p : default;

    /// <summary>The names the schema's <c>required</c> lists.</summary>
    internal static HashSet<string?> Required(JsonElement schema) =>
        schema.ValueKind == JsonValueKind.Object && schema.TryGetProperty("required", out var r) && r.ValueKind == JsonValueKind.Array
            ? r.EnumerateArray().Select(e => e.GetString()).ToHashSet()
            : [];
}
