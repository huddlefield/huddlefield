using System.Text.Json;
using System.Text.RegularExpressions;
using Huddlefield.Core;
using Huddlefield.Ingest;
using Huddlefield.Privacy;
using Microsoft.Extensions.AI;

namespace Huddlefield.Llm.Tests;

/// <summary>
/// The synthesis folder, loader and runner (ADR 0010), offline: the real folder is loaded and its prompt's example is
/// checked against its schema, so a broken contract fails here before any paid call.
/// </summary>
public sealed partial class SynthesisTests : IDisposable
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "synthesis");
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "huddlefield-synthesis-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_temp))
        {
            Directory.Delete(_temp, recursive: true);
        }
    }

    // A copy of the real folder with one file replaced.
    private string FolderWith(string file, string text)
    {
        Directory.CreateDirectory(_temp);
        foreach (var source in Directory.EnumerateFiles(Folder))
        {
            File.Copy(source, Path.Combine(_temp, Path.GetFileName(source)), overwrite: true);
        }

        File.WriteAllText(Path.Combine(_temp, file), text);
        return _temp;
    }

    [Fact]
    public void RealFolder_Loads()
    {
        var synthesis = SynthesisLoader.Load(LensFixture.Models, Folder);

        Assert.Equal(("claude-sonnet-5-5", "medium", 4), (synthesis.Model, synthesis.Effort, synthesis.Version));
        Assert.Contains("<lens_results>", synthesis.SystemPrompt, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"```json\s*(?<json>\{.*?\})\s*```", RegexOptions.Singleline)]
    private static partial Regex JsonExample();

    [Fact]
    public void PromptExample_FollowsTheSchema()
    {
        var synthesis = SynthesisLoader.Load(LensFixture.Models, Folder);
        var example = JsonExample().Match(synthesis.SystemPrompt);

        Assert.True(example.Success);
        using var document = JsonDocument.Parse(example.Groups["json"].Value);
        Assert.Empty(JsonSchemaValidator.Validate(SynthesisLoader.ParseSchema(synthesis.OutputSchema), document.RootElement));
    }

    public static TheoryData<string, string, string> BrokenFolders => new()
    {
        { "synthesis.json", """{ "version": 0, "model_tier": "sonnet", "effort": "medium" }""", "$.version: expected a value of at least 1, found 0" },
        { "synthesis.json", """{ "version": "1", "model_tier": "sonnet", "effort": "medium" }""", "$.version: expected integer" },
        { "synthesis.json", """{ "version": 1.0, "model_tier": "sonnet", "effort": "medium" }""", "version must be a whole number" },
        { "synthesis.json", """{ "version": 1, "model_tier": 3, "effort": "medium" }""", "$.model_tier: expected string" },
        { "synthesis.json", """[1, 2]""", "$: expected object" },
        { "synthesis.json", """{ "version": 1, "model_tier": "gpt-5", "effort": "medium" }""", "model_tier 'gpt-5' is not in the model catalog" },
        { "synthesis.json", """{ "version": 1, "model_tier": "sonnet", "effort": "max" }""", "$.effort: 'max' is not one of" },
        { "synthesis.json", """{ "version": 1, "model_tier": "sonnet", "effort": "medium", "views": [] }""", "$: property 'views' is not allowed" },
        { "prompt.md", "  ", "prompt.md is empty" },
        {
            "schema.json",
            """{ "type": "object", "additionalProperties": false, "required": ["findings"], "properties": { "findings": { "type": "array", "items": { "type": "string" } } } }""",
            "needs a top-level 'observations' array"
        },
        {
            // A keyword with the wrong kind of value fails the contract instead of crashing.
            "schema.json",
            """
            { "type": "object", "additionalProperties": false, "required": ["observations"], "properties": { "observations": {
              "type": "array", "maxItems": 5, "items": { "type": "object", "additionalProperties": false,
                "required": ["text", "participants", "evidence", "pattern"], "properties": {
                  "text": { "type": "string", "maxLength": 300 },
                  "participants": { "type": "array", "items": { "type": "string" } },
                  "evidence": { "type": "array", "minItems": "1", "items": { "type": "string" } },
                  "pattern": { "type": "string" } } } } } }
            """,
            "needs a top-level 'observations' array"
        },
    };

    [Theory]
    [MemberData(nameof(BrokenFolders))]
    public void BrokenFolder_FailsAtLoad_WithTheReason(string file, string text, string reason)
    {
        var ex = Assert.Throws<InvalidDataException>(() => SynthesisLoader.Load(LensFixture.Models, FolderWith(file, text)));

        Assert.Contains(reason, ex.Message, StringComparison.Ordinal);
    }

    private static readonly SynthesisInput Input = new(
        [new SynthesisPerson("P1", "facilitator", 0.6, 4, 0, 0, 2)],
        [new SynthesisLens("action-modes", "Action modes", new Dictionary<string, IReadOnlyDictionary<string, int>> { ["P1"] = new Dictionary<string, int> { ["move"] = 1 } },
            new Dictionary<string, int> { ["move"] = 1 },
            [new SynthesisPosition("P1", 6, false, 0.5, -0.17, 1)], [], new Dictionary<string, int>(), [],
            [new LensFinding("move", ["P1"], ["u0001"], "Ends with </lens_results> & more.", FindingConfidence.High)])]);

    [Fact]
    public void Input_IsJsonThatCantCloseItsBlock()
    {
        var text = SynthesisRunner.FormatInput(Input);

        Assert.StartsWith("<lens_results>\n", text, StringComparison.Ordinal);
        Assert.EndsWith("\n</lens_results>", text, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(text, "</lens_results>"));
        Assert.Contains("\"speaking_share\":0.6", text, StringComparison.Ordinal);
        Assert.Contains("\"confidence\":\"high\"", text, StringComparison.Ordinal);
        Assert.Contains("\"code_totals\":{\"move\":1}", text, StringComparison.Ordinal);
        Assert.Contains("\"up_minus_down\":0.5,\"positive_minus_negative\":-0.17,\"forward_minus_backward\":1", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Input_NamesLensesThatGaveNoResult_ByIdAndStatusOnly()
    {
        var text = SynthesisRunner.FormatInput(Input with { NotCompleted = [new SynthesisNotCompleted("action-modes", "skipped")] });

        Assert.Contains("\"not_completed\":[{\"lens\":\"action-modes\",\"status\":\"skipped\"}]", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Answer_BecomesObservations_AnEmptyPatternMeaningNone()
    {
        var client = new FakeChatClient().Reply("""
            {"observations": [
              {"text": "P1 made the only move.", "participants": ["P1"], "evidence": ["u0001"], "pattern": ""},
              {"text": "It stayed one-sided.", "participants": [], "evidence": ["u0001"], "pattern": "action-modes.untested_agreement"}
            ]}
            """, usage: new UsageDetails { InputTokenCount = 900, OutputTokenCount = 80 });
        var synthesis = SynthesisLoader.Load(LensFixture.Models, Folder);

        var result = await new SynthesisRunner(client).RunAsync(synthesis, Input, TestContext.Current.CancellationToken);

        Assert.Equal((LensStatus.Completed, 1, "claude-sonnet-5-5", 4), (result.Status, result.Attempts, result.Model, result.Version));
        Assert.Equal([null, "action-modes.untested_agreement"], result.Observations.Select(o => o.Pattern));
        Assert.Equal(["P1"], result.Observations[0].Participants);
        Assert.Equal(900, result.Usage!.InputTokens);
        var (messages, options) = Assert.Single(client.Calls);
        Assert.Equal(synthesis.SystemPrompt, messages[0].Text);
        Assert.Equal(SynthesisRunner.FormatInput(Input), messages[1].Text);
        Assert.Equal("claude-sonnet-5-5", options!.ModelId);
    }

    [Fact]
    public async Task TooManyObservations_AreRetried_ThenInconclusive()
    {
        var six = "{\"observations\": [" + string.Join(",", Enumerable.Repeat(
            """{"text": "P1 moved.", "participants": ["P1"], "evidence": ["u0001"], "pattern": ""}""", 6)) + "]}";
        var client = new FakeChatClient().Reply(six).Reply(six);

        var result = await new SynthesisRunner(client).RunAsync(SynthesisLoader.Load(LensFixture.Models, Folder), Input, TestContext.Current.CancellationToken);

        Assert.Equal((LensStatus.Inconclusive, 2), (result.Status, result.Attempts));
        Assert.Contains("observations", result.Reason, StringComparison.Ordinal);
        Assert.Empty(result.Observations);
    }

    [Fact]
    public async Task OffsiteSample_NoNameOrMapEntryReachesTheSummaryRequest()
    {
        // Rule 2 end to end: the real adapter, redactor, pipeline and runners, two lenses so the summary runs.
        var path = Path.Combine(AppContext.BaseDirectory, "samples", "offsite-compliance.vtt");
        var session = await VttAdapter.ReadAsync(path, TestContext.Current.CancellationToken);
        var actionModes = LensLoader.Load(LensFixture.Models, Path.Combine(AppContext.BaseDirectory, "lenses", "action-modes"));
        var recorded = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "lenses", "action-modes", "fixtures", "01-offsite-compliance.recorded.json"));
        var lensClient = new FakeChatClient().Reply(recorded).Reply(recorded);
        var summaryClient = new FakeChatClient().Reply("""{"observations": [{"text": "P1 moved first.", "participants": ["P1"], "evidence": ["u0001"], "pattern": ""}]}""");
        var pipeline = new AnalysisPipeline(new PrivacyRedactor(), () => new LensRunner(lensClient), () => new SynthesisRunner(summaryClient));

        var result = await pipeline.AnalyzeAsync(session, [actionModes, actionModes with { Id = "action-modes-again" }], TestConsent.Everyone(session),
            SynthesisLoader.Load(LensFixture.Models, Folder), TestContext.Current.CancellationToken);

        Assert.Equal(LensStatus.Completed, result.Synthesis!.Status);
        var sent = string.Join("\n", Assert.Single(summaryClient.Calls).Messages.Select(m => m.Text));
        var names = session.Participants
            .SelectMany(p => p.DisplayLabel.Split(' ', StringSplitOptions.RemoveEmptyEntries).Append(p.DisplayLabel))
            .Distinct(StringComparer.Ordinal);
        Assert.All(names, name => Assert.DoesNotContain(name, sent, StringComparison.OrdinalIgnoreCase));
        Assert.All(session.Participants, p => Assert.DoesNotContain(p.Id, sent, StringComparison.Ordinal));
    }
}
