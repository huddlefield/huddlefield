using System.Text.Json;
using Huddlefield.Llm;

namespace Huddlefield.Evals;

/// <summary>
/// The judge's folder, <c>evals/selection/judge/</c>: judge.json (version, model_tier, effort), prompt.md and schema.json,
/// read by the loader production uses for its call folders, so the model comes from <c>lenses/models.json</c>.
/// </summary>
internal sealed record JudgeDefinition(string Model, string Effort, string SystemPrompt, JsonElement Schema, int Version)
{
    public const string ManifestFile = "judge.json";
    public const string FolderName = "judge";

    public static JudgeDefinition Load(ModelCatalog models, string folder)
    {
        JsonElement schema = default;
        var contents = CallFolder.Load(models, folder, ManifestFile, "Selection judge", text => schema = ParseSchema(text));
        return new JudgeDefinition(contents.Model, contents.Effort, contents.Prompt, schema, contents.Version);
    }

    // Each verdict a required boolean after its required reason, so the judge reasons before it decides.
    internal static JsonElement ParseSchema(string text) => CallFolder.ParseSchema(text, "selection judge", schema =>
        {
            var fields = CallFolder.Properties(schema);
            var required = CallFolder.Required(schema);
            return fields.ValueKind == JsonValueKind.Object
                && new[] { (Grader.BehaviourOnly, "behaviour_reason"), (Grader.Supported, "support_reason") }.All(p =>
                    required.Contains(p.Item1) && required.Contains(p.Item2)
                    && fields.TryGetProperty(p.Item1, out var verdict) && CallFolder.IsType(verdict, "boolean")
                    && fields.TryGetProperty(p.Item2, out var reason) && CallFolder.IsType(reason, "string"));
        },
        "A selection judge schema needs required behaviour_only and supported (booleans) with behaviour_reason and support_reason (strings).");
}
