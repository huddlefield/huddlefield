using System.Globalization;
using System.Text.Json;
using Huddlefield.Core;

namespace Huddlefield.Llm;

/// <summary>
/// Reads a lens folder (<c>lens.json</c>, <c>prompt.md</c>, <c>schema.json</c>) into a <see cref="LensDefinition"/>
/// and rejects a broken lens at load time, before any model call (ADR 0005).
/// </summary>
/// <remarks>
/// <c>lens.json</c> may contain comments and trailing commas. It is checked against
/// <c>lenses/lens.manifest.schema.json</c> (embedded here), then the output schema against the finding contract.
/// <c>consent_scope</c> becomes <see cref="LensDefinition.ConsentScope"/> (rule 5) and <c>version</c>
/// <see cref="LensDefinition.Version"/>, <c>views</c> <see cref="LensDefinition.Views"/> and <c>patterns</c>
/// <see cref="LensDefinition.Patterns"/> (ADR 0009). <c>citation</c> becomes <see cref="LensDefinition.Citation"/> (the <c>lens://</c> resource, M6 Step 4); <c>chunking</c> becomes <see cref="LensDefinition.Chunking"/> (M4 Step 7). Reading is synchronous on purpose: three small files, read once at startup
/// before the pipeline runs; add an async variant when a caller needs one.
/// </remarks>
public static class LensLoader
{
    private const string ManifestFile = "lens.json";
    private const string PromptFile = "prompt.md";
    private const string SchemaFile = "schema.json";

    // Static initializers run in textual order: the text must be read before it is parsed.
    internal static string ManifestSchemaText { get; } = CheckedJson.ReadEmbedded("Huddlefield.Llm.lens.manifest.schema.json", "The lens manifest schema");

    private static readonly JsonElement ManifestSchema = CheckedJson.ParseSchema(ManifestSchemaText);

    private static readonly Dictionary<string, LensView> ViewNames = new(StringComparer.Ordinal)
    {
        ["code_table"] = LensView.CodeTable,
        ["finding_list"] = LensView.FindingList,
        ["sequence_patterns"] = LensView.SequencePatterns,
        ["position_plot"] = LensView.PositionPlot,
        ["reply_matrix"] = LensView.ReplyMatrix,
    };

    private static readonly Dictionary<string, FindingShape> ShapeNames = new(StringComparer.Ordinal)
    {
        ["acts"] = FindingShape.Acts,
        ["replies"] = FindingShape.Replies,
    };

    // The manifest schema already limits consent_scope to scopes a lens can need; this only maps the name.
    private static ConsentScope ParseConsentScope(string name) =>
        ConsentNames.TryParseScope(name, out var scope) ? scope : throw new InvalidDataException($"Unknown consent_scope '{name}'.");

    /// <summary>
    /// Every lens folder under <paramref name="lensesRoot"/> (each folder with a <c>lens.json</c>, in ordinal order).
    /// A folder that can't be loaded is returned in <c>Skipped</c> with why, so each caller decides whether that is a
    /// note or a failure.
    /// </summary>
    /// <exception cref="IOException">The root can't be listed.</exception>
    /// <exception cref="UnauthorizedAccessException">The root can't be listed.</exception>
    public static (IReadOnlyList<LensDefinition> Lenses, IReadOnlyList<(string Folder, Exception Error)> Skipped) LoadAll(
        ModelCatalog models, string lensesRoot)
    {
        ArgumentNullException.ThrowIfNull(models);
        ArgumentException.ThrowIfNullOrWhiteSpace(lensesRoot);
        var lenses = new List<LensDefinition>();
        var skipped = new List<(string, Exception)>();
        foreach (var folder in Directory.EnumerateDirectories(lensesRoot)
            .Where(d => File.Exists(Path.Combine(d, ManifestFile)))
            .Order(StringComparer.Ordinal))
        {
            try
            {
                lenses.Add(Load(models, folder));
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                skipped.Add((folder, ex));
            }
        }

        return (lenses, skipped);
    }

    /// <param name="models">Maps <c>model_tier</c> to a model id (<c>lenses/models.json</c>).</param>
    /// <param name="folder">The lens folder.</param>
    /// <exception cref="InvalidDataException">The folder is not a valid lens; the message names the folder and why.</exception>
    public static LensDefinition Load(ModelCatalog models, string folder)
    {
        ArgumentNullException.ThrowIfNull(models);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Directory.Exists(path))
        {
            throw Invalid(path, "folder not found");
        }

        var manifest = ReadManifest(path);
        var prompt = ReadRequired(path, PromptFile);
        if (string.IsNullOrWhiteSpace(prompt))
        {
            throw Invalid(path, $"{PromptFile} is empty");
        }

        var schema = ReadRequired(path, SchemaFile);
        try
        {
            LensContract.ParseSchema(schema);
        }
        catch (ArgumentException ex)
        {
            throw Invalid(path, $"{SchemaFile}: {ex.Message}");
        }

        // The manifest schema's enum already limits effort; this keeps load and run on one contract.
        var effort = manifest.GetProperty("effort").GetString()!;
        try
        {
            LensContract.ParseEffort(effort);
        }
        catch (ArgumentException ex)
        {
            throw Invalid(path, $"{ManifestFile}: {ex.Message}");
        }

        var id = manifest.GetProperty("id").GetString()!;
        var folderName = Path.GetFileName(path);
        if (!string.Equals(id, folderName, StringComparison.Ordinal))
        {
            throw Invalid(path, $"id '{id}' does not match the folder name '{folderName}'");
        }

        var tier = manifest.GetProperty("model_tier").GetString()!;
        var model = models.Find(tier) ?? throw Invalid(path, $"model_tier '{tier}' is not in the model catalog ({models.Names})");

        var codes = LensContract.Codes(schema);
        var views = ReadViews(path, manifest);
        if (views?.Contains(LensView.PositionPlot) == true && codes.FirstOrDefault(c => InteractionField.Direction(c) is null) is { } notDirection)
        {
            throw Invalid(path, $"{ManifestFile}: view position_plot needs interaction-field direction codes (AVE, or U/D, P/N, F/B in that order); {SchemaFile} allows '{notDirection}'");
        }

        // The manifest schema's enum limits the names; the map fails loudly if the two ever drift apart.
        var shape = manifest.TryGetProperty("findings", out var findings) ? ShapeNames[findings.GetString()!] : FindingShape.Acts;
        if (views?.Contains(LensView.ReplyMatrix) == true && shape != FindingShape.Replies)
        {
            throw Invalid(path, $"{ManifestFile}: view reply_matrix needs \"findings\": \"replies\"");
        }

        var patterns = ReadPatterns(path, manifest, views ?? LensDefinition.DefaultViews, codes);

        // The manifest schema requires all three keys and their minimums; it accepts 12000.0 as an integer, and a value
        // past Int32 is no limit anyone means, so each is read as a whole number or the lens is refused.
        int Whole(JsonElement chunk, string key) => chunk.GetProperty(key).TryGetInt32(out var value)
            ? value
            : throw Invalid(path, $"{ManifestFile}: chunking.{key} must be a whole number such as 150, written without a decimal point");
        var chunking = manifest.TryGetProperty("chunking", out var chunk)
            ? new LensChunking(Whole(chunk, "max_utterances"), Whole(chunk, "max_tokens"), Whole(chunk, "overlap_utterances"))
            : null;

        var requires = manifest.GetProperty("requires");
        return new LensDefinition(
            id,
            model.Id,
            effort,
            prompt,
            schema,
            new LensRequirements(
                requires.GetProperty("timestamps").GetBoolean(),
                requires.GetProperty("min_minutes").GetDouble() * 60),
            manifest.GetProperty("framework").GetString()!,
            codes,
            ParseConsentScope(manifest.GetProperty("consent_scope").GetString()!),
            manifest.GetProperty("version").GetInt32(),
            views,
            patterns,
            shape,
            chunking,
            manifest.GetProperty("citation").GetString());
    }

    // The schema's enums limit the names; uniqueness is checked here (the validator has no uniqueItems).
    private static List<LensView>? ReadViews(string path, JsonElement manifest)
    {
        if (!manifest.TryGetProperty("views", out var views))
        {
            return null;
        }

        var names = views.EnumerateArray().Select(v => v.GetString()!).ToList();
        return Duplicate(names) is { } twice
            ? throw Invalid(path, $"{ManifestFile}: view '{twice}' is listed more than once")
            : [.. names.Select(n => ViewNames[n])];
    }

    // A detector runs only on a lens that shows its result and has every code it reads.
    private static List<string>? ReadPatterns(string path, JsonElement manifest, IReadOnlyList<LensView> views, IReadOnlyList<string> codes)
    {
        if (!manifest.TryGetProperty("patterns", out var patterns))
        {
            return null;
        }

        var ids = patterns.EnumerateArray().Select(p => p.GetString()!).ToList();
        if (Duplicate(ids) is { } twice)
        {
            throw Invalid(path, $"{ManifestFile}: pattern '{twice}' is listed more than once");
        }

        if (!views.Contains(LensView.SequencePatterns))
        {
            throw Invalid(path, $"{ManifestFile}: patterns need the sequence_patterns view to be shown");
        }

        foreach (var id in ids)
        {
            var detector = PatternDetectors.Find(id) ?? throw Invalid(path, $"{ManifestFile}: unknown pattern '{id}'");
            if (detector.Codes.FirstOrDefault(c => !codes.Contains(c, StringComparer.Ordinal)) is { } missing)
            {
                throw Invalid(path, $"{ManifestFile}: pattern '{id}' reads code '{missing}', which {SchemaFile} does not allow");
            }
        }

        return ids;
    }

    private static string? Duplicate(IEnumerable<string> names) =>
        names.GroupBy(n => n, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1)?.Key;

    private static JsonElement ReadManifest(string path)
    {
        var read = CheckedJson.Read(ReadRequired(path, ManifestFile), ManifestSchema, ManifestFile, "the lens manifest schema");
        return read.Problem is { } problem ? throw Invalid(path, problem) : read.Value;
    }

    private static string ReadRequired(string path, string file)
    {
        var filePath = Path.Combine(path, file);
        return File.Exists(filePath) ? File.ReadAllText(filePath) : throw Invalid(path, $"missing {file}");
    }

    private static InvalidDataException Invalid(string path, string reason) =>
        new(string.Create(CultureInfo.InvariantCulture, $"Lens '{path}': {reason}"));
}
