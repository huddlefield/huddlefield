using System.Text.Json;

namespace Huddlefield.Llm;

/// <summary>
/// Parses a JSON data file (a lens manifest, synthesis.json, the model catalog) and checks it against its schema.
/// It returns the problem as text and leaves the exception to the caller, so each loader keeps its own message prefix.
/// </summary>
internal static class CheckedJson
{
    // Comments and trailing commas are allowed in the files people edit by hand.
    private static readonly JsonDocumentOptions Options = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <param name="text">The file's text.</param>
    /// <param name="schema">The schema the file must follow.</param>
    /// <param name="subject">What the problem is about, usually the file name: "lens.json is not valid JSON: …".</param>
    /// <param name="schemaName">How the schema is named in the message: "does not match the lens manifest schema".</param>
    /// <returns>The parsed value and no problem, or a problem that names <paramref name="subject"/> and lists every error.</returns>
    internal static Result Read(string text, JsonElement schema, string subject, string schemaName)
    {
        JsonElement value;
        try
        {
            using var document = JsonDocument.Parse(text, Options);
            value = document.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            return new Result(default, $"{subject} is not valid JSON: {ex.Message}");
        }

        var errors = JsonSchemaValidator.Validate(schema, value);
        return errors.Count == 0
            ? new Result(value, null)
            : new Result(default, $"{subject} does not match {schemaName}:\n- " + string.Join("\n- ", errors));
    }

    /// <summary>The text of a schema embedded in Huddlefield.Llm from a repo file, so a test can compare the two.</summary>
    /// <param name="resource">The manifest resource name, e.g. <c>Huddlefield.Llm.models.schema.json</c>.</param>
    /// <param name="what">How the schema is named if it is missing: "the model catalog schema".</param>
    internal static string ReadEmbedded(string resource, string what)
    {
        using var stream = typeof(CheckedJson).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"{what} is not embedded in Huddlefield.Llm.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Parses a schema and makes sure the validator supports everything it uses.</summary>
    internal static JsonElement ParseSchema(string text)
    {
        using var document = JsonDocument.Parse(text);
        var schema = document.RootElement.Clone();
        JsonSchemaValidator.EnsureSupported(schema);
        return schema;
    }

    /// <param name="Value">The parsed file; only meaningful when <paramref name="Problem"/> is null.</param>
    /// <param name="Problem">Why the file was refused, or null.</param>
    internal readonly record struct Result(JsonElement Value, string? Problem);
}
