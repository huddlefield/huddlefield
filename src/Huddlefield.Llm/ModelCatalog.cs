using System.Text.Json;
using System.Text.RegularExpressions;

namespace Huddlefield.Llm;

/// <summary>
/// The models lenses can run on, read from <c>lenses/models.json</c> (M4 Step 2): model ids are data, so a new model is
/// a reviewed one-line change, not a code change. A lens names an entry with <c>model_tier</c>; the coach can pick
/// another one per run with <c>analyze --model</c>.
/// </summary>
public sealed partial record ModelCatalog(IReadOnlyList<ModelEntry> Models)
{
    public const string FileName = "models.json";

    internal static string SchemaText { get; } = CheckedJson.ReadEmbedded("Huddlefield.Llm.models.schema.json", "The model catalog schema");

    private static readonly JsonElement Schema = CheckedJson.ParseSchema(SchemaText);

    [GeneratedRegex(@"^[a-z0-9][a-z0-9.\-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    /// <summary>The entry named <paramref name="name"/> (ignoring case and surrounding space), or null.</summary>
    public ModelEntry? Find(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Models.FirstOrDefault(m => string.Equals(m.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The names, in file order, for messages.</summary>
    public string Names => string.Join(", ", Models.Select(m => m.Name));

    /// <summary>Reads <c>models.json</c> from the lenses folder.</summary>
    /// <exception cref="InvalidDataException">It is missing or invalid; the message says why.</exception>
    public static ModelCatalog Load(string lensesRoot)
    {
        ArgumentNullException.ThrowIfNull(lensesRoot);
        var path = Path.Combine(lensesRoot, FileName);
        if (!File.Exists(path))
        {
            throw new InvalidDataException($"Model catalog not found: {path}.");
        }

        return Parse(File.ReadAllText(path), path);
    }

    /// <exception cref="InvalidDataException">The text is not a valid catalog.</exception>
    internal static ModelCatalog Parse(string json, string source)
    {
        var read = CheckedJson.Read(json, Schema, source, "the model catalog schema");
        if (read.Problem is { } parseProblem)
        {
            throw new InvalidDataException(parseProblem);
        }

        var root = read.Value;

        var models = root.GetProperty("models").EnumerateArray()
            .Select(m => new ModelEntry(m.GetProperty("name").GetString()!.Trim(), m.GetProperty("provider").GetString()!, m.GetProperty("id").GetString()!.Trim()))
            .ToList();
        var problem =
            models.FirstOrDefault(m => !NamePattern().IsMatch(m.Name)) is { } badName
                ? $"model name '{badName.Name}' must be lower-case letters, digits, dots and dashes"
            : models.GroupBy(m => m.Name, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } duplicate
                ? $"model name '{duplicate.Key}' is listed more than once"
            : models.FirstOrDefault(m => m.Id.Length == 0) is { } blank
                ? $"model '{blank.Name}' has an empty id"
            : null;
        return problem is null ? new ModelCatalog(models) : throw new InvalidDataException($"{source}: {problem}.");
    }
}
