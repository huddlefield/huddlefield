using Huddlefield.Core;

namespace Huddlefield.Llm.Tests;

public sealed class LensLoaderTests : IDisposable
{
    private const string Manifest = """
        {
          // Comments and trailing commas are allowed, so authors can annotate choices.
          "$schema": "../lens.manifest.schema.json",
          "id": "sample",
          "version": 1,
          "framework": "Sample framework",
          "citation": "Author (2020)",
          "requires": { "timestamps": true, "speaker_labels": true, "min_minutes": 2.5 },
          "consent_scope": "group",
          "model_tier": "sonnet",
          "effort": "medium",
          "chunking": { "max_utterances": 150, "max_tokens": 12000, "overlap_utterances": 6 },
        }
        """;

    private const string Schema = """
        {
          "type": "object", "additionalProperties": false, "required": ["findings"],
          "properties": { "findings": { "type": "array", "items": {
            "type": "object", "additionalProperties": false,
            "required": ["code", "participants", "evidence", "rationale", "confidence"],
            "properties": {
              "code": { "type": "string", "enum": ["move", "follow"] },
              "participants": { "type": "array", "items": { "type": "string" } },
              "evidence": { "type": "array", "minItems": 1, "items": { "type": "string" } },
              "rationale": { "type": "string", "maxLength": 300 },
              "confidence": { "type": "string", "enum": ["low", "medium", "high"] }
            } } } }
        }
        """;

    private static readonly ModelCatalog Models = ModelCatalog.Load(Path.Combine(AppContext.BaseDirectory, "lenses"));

    private readonly string _root = Path.Combine(Path.GetTempPath(), "huddlefield-lens-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // Writes a lens folder; null content leaves that file out.
    private string WriteLens(string folder = "sample", string? manifest = Manifest, string? prompt = "You code acts.", string? schema = Schema)
    {
        var path = Path.Combine(_root, folder);
        Directory.CreateDirectory(path);
        if (manifest is not null)
        {
            File.WriteAllText(Path.Combine(path, "lens.json"), manifest);
        }

        if (prompt is not null)
        {
            File.WriteAllText(Path.Combine(path, "prompt.md"), prompt);
        }

        if (schema is not null)
        {
            File.WriteAllText(Path.Combine(path, "schema.json"), schema);
        }

        return path;
    }

    private static string ManifestWith(string oldText, string newText)
    {
        Assert.Contains(oldText, Manifest, StringComparison.Ordinal);
        return Manifest.Replace(oldText, newText, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidFolder_BecomesALensDefinition()
    {
        var lens = LensLoader.Load(Models, WriteLens());

        Assert.Equal("sample", lens.Id);
        Assert.Equal("claude-sonnet-5-5", lens.Model);
        Assert.Equal("medium", lens.Effort);
        Assert.Equal("You code acts.", lens.SystemPrompt);
        Assert.Equal(Schema, lens.OutputSchema);
        Assert.Equal(new LensRequirements(NeedsTimestamps: true, MinimumDurationSeconds: 150), lens.Requirements);
        Assert.Equal(ConsentScope.Group, lens.ConsentScope);
        Assert.Equal(1, lens.Version);
        Assert.Equal("Sample framework", lens.Framework);
        Assert.Equal(["move", "follow"], lens.Codes);
        Assert.Equal(new LensChunking(MaxUtterances: 150, MaxTokens: 12000, OverlapUtterances: 6), lens.Chunking);
    }

    [Fact]
    public void WithoutChunking_EverySessionIsSentWhole()
    {
        var lens = LensLoader.Load(Models, WriteLens(manifest: ManifestWith("\"chunking\": { \"max_utterances\": 150, \"max_tokens\": 12000, \"overlap_utterances\": 6 },", "")));

        Assert.Null(lens.Chunking);
    }

    [Theory]
    [InlineData("haiku", "claude-haiku-5-5")]
    [InlineData("sonnet", "claude-sonnet-5-5")]
    [InlineData("opus", "claude-opus-5-5")]
    public void ModelTier_MapsToAModelId(string tier, string model)
    {
        var lens = LensLoader.Load(Models, WriteLens(manifest: ManifestWith("\"sonnet\"", $"\"{tier}\"")));

        Assert.Equal(model, lens.Model);
    }

    [Fact]
    public void ModelTier_NotInTheCatalog_Fails()
    {
        var ex = Assert.Throws<InvalidDataException>(() => LensLoader.Load(Models, WriteLens(manifest: ManifestWith("\"sonnet\"", "\"gpt-5\""))));

        Assert.Contains("model_tier 'gpt-5' is not in the model catalog (haiku, sonnet, opus)", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TrailingSlash_IsAccepted()
    {
        var lens = LensLoader.Load(Models, WriteLens() + Path.DirectorySeparatorChar);

        Assert.Equal("sample", lens.Id);
    }

    public static TheoryData<string, string> BrokenManifests => new()
    {
        { ManifestWith("\"effort\": \"medium\"", "\"effort\": \"max\""), "$.effort: 'max' is not one of low, medium, high, xhigh" },
        { ManifestWith("\"model_tier\": \"sonnet\"", "\"model_tier\": \"\""), "$.model_tier" },
        { ManifestWith("\"citation\": \"Author (2020)\",", ""), "$: missing required property 'citation'" },
        { ManifestWith("\"version\": 1", "\"version\": 0"), "$.version: expected a value of at least 1, found 0" },
        { ManifestWith("\"max_utterances\": 150", "\"max_utterances\": 0"), "$.chunking.max_utterances: expected a value of at least 1, found 0" },
        { ManifestWith("\"max_tokens\": 12000", "\"max_tokens\": 12000.0"), "chunking.max_tokens must be a whole number" },
        { ManifestWith("\"max_tokens\": 12000", "\"max_tokens\": 9999999999"), "chunking.max_tokens must be a whole number" },
        { ManifestWith("\"max_utterances\": 150, ", ""), "$.chunking: missing required property 'max_utterances'" },
        { ManifestWith("\"consent_scope\": \"group\"", "\"consent_scope\": \"group\", \"owner\": \"me\""), "$: property 'owner' is not allowed" },
        { ManifestWith("\"min_minutes\": 2.5", "\"min_minutes\": \"5\""), "$.requires.min_minutes: expected number, found string" },
        { "{ \"id\": ", "lens.json is not valid JSON" },
        { WithViews("[\"code_table\", \"timeline\"]"), "$.views[1]: 'timeline' is not one of code_table, finding_list, sequence_patterns, position_plot, reply_matrix" },
        { WithViews("[\"reply_matrix\"]"), "view reply_matrix needs \"findings\": \"replies\"" },
        { ManifestWith("\"effort\": \"medium\",", "\"effort\": \"medium\", \"findings\": \"pairs\","), "$.findings: 'pairs' is not one of acts, replies" },
        { WithViews("[\"position_plot\"]"), "view position_plot needs interaction-field direction codes (AVE, or U/D, P/N, F/B in that order); schema.json allows 'move'" },
        { WithViews("[\"code_table\", \"code_table\"]"), "view 'code_table' is listed more than once" },
        { WithViews("[\"code_table\"]", "[\"action-modes.untested_agreement\"]"), "patterns need the sequence_patterns view to be shown" },
        { WithViews("[\"sequence_patterns\"]", "[\"action-modes.proposal_objection_loop\"]"), "pattern 'action-modes.proposal_objection_loop' reads code 'oppose', which schema.json does not allow" },
        { WithViews("[\"sequence_patterns\"]", "[\"action-modes.untested_agreement\", \"action-modes.untested_agreement\"]"), "pattern 'action-modes.untested_agreement' is listed more than once" },
        { WithViews("[\"sequence_patterns\"]", "[\"action-modes.covert_opposition\"]"), "$.patterns[0]: 'action-modes.covert_opposition' is not one of" },
    };

    private static string WithViews(string views, string? patterns = null) =>
        ManifestWith("\"effort\": \"medium\",", $"\"effort\": \"medium\", \"views\": {views},{(patterns is null ? "" : $" \"patterns\": {patterns},")}");

    [Fact]
    public void WithoutViews_TheLensGetsTheCodeTableAndFindingList_AndNoPatterns()
    {
        var lens = LensLoader.Load(Models, WriteLens());

        Assert.Equal([LensView.CodeTable, LensView.FindingList], lens.Views);
        Assert.Empty(lens.Patterns);
    }

    [Fact]
    public void ViewsAndPatterns_AreReadInOrder()
    {
        var lens = LensLoader.Load(Models, WriteLens(manifest: WithViews("[\"sequence_patterns\", \"code_table\"]", "[\"action-modes.untested_agreement\"]")));

        Assert.Equal([LensView.SequencePatterns, LensView.CodeTable], lens.Views);
        Assert.Equal(["action-modes.untested_agreement"], lens.Patterns);
    }

    [Fact]
    public void PositionPlot_LoadsWithDirectionCodes()
    {
        var schema = Schema.Replace("\"enum\": [\"move\", \"follow\"]", "\"enum\": [\"AVE\", \"UPF\", \"D\", \"NB\"]", StringComparison.Ordinal);

        var lens = LensLoader.Load(Models, WriteLens(manifest: WithViews("[\"position_plot\", \"finding_list\"]"), schema: schema));

        Assert.Equal([LensView.PositionPlot, LensView.FindingList], lens.Views);
    }

    [Theory]
    [InlineData("", FindingShape.Acts)]
    [InlineData("\"findings\": \"acts\",", FindingShape.Acts)]
    [InlineData("\"findings\": \"replies\", \"views\": [\"reply_matrix\", \"finding_list\"],", FindingShape.Replies)]
    public void Findings_AreActsUnlessTheLensSaysReplies(string keys, FindingShape shape)
    {
        var lens = LensLoader.Load(Models, WriteLens(manifest: ManifestWith("\"effort\": \"medium\",", "\"effort\": \"medium\", " + keys)));

        Assert.Equal(shape, lens.Shape);
    }

    [Fact]
    public void ManifestSchemaPatterns_AreTheDetectorCatalogue()
    {
        using var schema = System.Text.Json.JsonDocument.Parse(LensLoader.ManifestSchemaText);
        var listed = schema.RootElement.GetProperty("properties").GetProperty("patterns").GetProperty("items").GetProperty("enum")
            .EnumerateArray().Select(e => e.GetString());

        Assert.Equal(PatternDetectors.All.Select(d => d.Id), listed);
    }

    [Theory]
    [MemberData(nameof(BrokenManifests))]
    public void BrokenManifest_FailsWithTheFolderAndReason(string manifest, string expected)
    {
        var path = WriteLens(manifest: manifest);

        var ex = Assert.Throws<InvalidDataException>(() => LensLoader.Load(Models, path));

        Assert.Contains(path, ex.Message, StringComparison.Ordinal);
        Assert.Contains(expected, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("lens.json")]
    [InlineData("prompt.md")]
    [InlineData("schema.json")]
    public void MissingFile_FailsNamingTheFile(string file)
    {
        var path = WriteLens(
            manifest: file == "lens.json" ? null : Manifest,
            prompt: file == "prompt.md" ? null : "You code acts.",
            schema: file == "schema.json" ? null : Schema);

        var ex = Assert.Throws<InvalidDataException>(() => LensLoader.Load(Models, path));

        Assert.Contains($"missing {file}", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyPrompt_Fails()
    {
        var ex = Assert.Throws<InvalidDataException>(() => LensLoader.Load(Models, WriteLens(prompt: "  \n")));

        Assert.Contains("prompt.md is empty", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void IdThatDoesNotMatchTheFolder_Fails()
    {
        var ex = Assert.Throws<InvalidDataException>(() => LensLoader.Load(Models, WriteLens(folder: "other")));

        Assert.Contains("id 'sample' does not match the folder name 'other'", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SchemaBreakingTheFindingContract_FailsAtLoad()
    {
        var schema = Schema.Replace("\"rationale\", \"confidence\"", "\"rationale\"", StringComparison.Ordinal);

        var ex = Assert.Throws<InvalidDataException>(() => LensLoader.Load(Models, WriteLens(schema: schema)));

        Assert.Contains("schema.json", ex.Message, StringComparison.Ordinal);
        Assert.Contains("findings", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    // A free-string code would let model text into finding.code, so the store and trends; only a lens's own codes count.
    [InlineData("\"code\": { \"type\": \"string\" }")]
    [InlineData("\"code\": { \"type\": \"string\", \"enum\": [] }")]
    public void CodeWithoutAnEnum_FailsAtLoad(string code)
    {
        var schema = Schema.Replace("\"code\": { \"type\": \"string\", \"enum\": [\"move\", \"follow\"] }", code, StringComparison.Ordinal);
        Assert.NotEqual(Schema, schema);

        var ex = Assert.Throws<InvalidDataException>(() => LensLoader.Load(Models, WriteLens(schema: schema)));

        Assert.Contains("code (string enum)", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MalformedSchemaJson_FailsAtLoad()
    {
        var ex = Assert.Throws<InvalidDataException>(() => LensLoader.Load(Models, WriteLens(schema: "{ \"type\": ")));

        Assert.Contains("schema.json: The lens schema is not valid JSON", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingFolder_Fails()
    {
        var ex = Assert.Throws<InvalidDataException>(() => LensLoader.Load(Models, Path.Combine(_root, "nope")));

        Assert.Contains("folder not found", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RepositoryManifestSchema_IsTheOneTheLoaderUses()
    {
        // lenses/lens.manifest.schema.json is embedded in Huddlefield.Llm; editors read the file, the loader the copy.
        var repoFile = Path.Combine(AppContext.BaseDirectory, "lenses", "lens.manifest.schema.json");

        Assert.Equal(File.ReadAllText(repoFile), LensLoader.ManifestSchemaText);
    }
}
