using System.Text.Json;
using System.Text.RegularExpressions;
using Huddlefield.Core;
using Microsoft.Extensions.AI;

namespace Huddlefield.Llm.Tests;

/// <summary>
/// The remedy-selection folder, loader and runner (ADR 0012), offline: the real folder loads and its prompt's example
/// follows its schema, so a broken contract fails here before any paid call. The manifest checks are shared with the
/// synthesis folder and tested there.
/// </summary>
public sealed partial class SelectionTests : IDisposable
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "playbook", SelectionLoader.FolderName);
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "huddlefield-selection-tests-" + Guid.NewGuid().ToString("N"));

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
        var selection = SelectionLoader.Load(LensFixture.Models, Folder);

        Assert.Equal(("claude-sonnet-5-5", "low", 1), (selection.Model, selection.Effort, selection.Version));
        Assert.Contains("<selection_input>", selection.SystemPrompt, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"```json\s*(?<json>\{.*?\})\s*```", RegexOptions.Singleline)]
    private static partial Regex JsonExample();

    [Fact]
    public void PromptExample_FollowsTheSchema()
    {
        var selection = SelectionLoader.Load(LensFixture.Models, Folder);
        var example = JsonExample().Match(selection.SystemPrompt);

        Assert.True(example.Success);
        using var document = JsonDocument.Parse(example.Groups["json"].Value);
        Assert.Empty(JsonSchemaValidator.Validate(SelectionLoader.ParseSchema(selection.OutputSchema), document.RootElement));
    }

    private const string Contract = "needs top-level required remedies";

    public static TheoryData<string, string, string> BrokenFolders => new()
    {
        { "selection.json", """{ "version": 1, "model_tier": "gpt-5", "effort": "low" }""", "Remedy selection '" },
        { "prompt.md", "  ", "prompt.md is empty" },
        { "schema.json", "{ not json", "not valid JSON" },
        {
            "schema.json",
            """{ "type": "object", "additionalProperties": false, "required": ["remedies", "explanation"], "properties": { "remedies": { "type": "array", "maxItems": 2, "items": { "type": "string" } }, "explanation": { "type": "string", "maxLength": 500 }, "evidence": { "type": "array", "minItems": 1, "items": { "type": "string" } } } }""",
            Contract
        },
        {
            // Unbounded remedies.
            "schema.json",
            """{ "type": "object", "additionalProperties": false, "required": ["remedies", "explanation", "evidence"], "properties": { "remedies": { "type": "array", "items": { "type": "string" } }, "explanation": { "type": "string", "maxLength": 500 }, "evidence": { "type": "array", "minItems": 1, "items": { "type": "string" } } } }""",
            Contract
        },
        {
            // Evidence may be empty.
            "schema.json",
            """{ "type": "object", "additionalProperties": false, "required": ["remedies", "explanation", "evidence"], "properties": { "remedies": { "type": "array", "maxItems": 2, "items": { "type": "string" } }, "explanation": { "type": "string", "maxLength": 500 }, "evidence": { "type": "array", "minItems": 0, "items": { "type": "string" } } } }""",
            Contract
        },
        {
            // A keyword with the wrong kind of value fails the contract instead of crashing.
            "schema.json",
            """{ "type": "object", "additionalProperties": false, "required": ["remedies", "explanation", "evidence"], "properties": { "remedies": { "type": "array", "maxItems": 2, "items": { "type": "string" } }, "explanation": { "type": "string", "maxLength": 500 }, "evidence": { "type": "array", "minItems": 1.5, "items": { "type": "string" } } } }""",
            Contract
        },
    };

    [Theory]
    [MemberData(nameof(BrokenFolders))]
    public void BrokenFolder_FailsAtLoad_WithTheReason(string file, string text, string reason)
    {
        var ex = Assert.Throws<InvalidDataException>(() => SelectionLoader.Load(LensFixture.Models, FolderWith(file, text)));

        Assert.Contains(reason, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingFolder_FailsAtLoad() =>
        Assert.Throws<InvalidDataException>(() => SelectionLoader.Load(LensFixture.Models, Path.Combine(_temp, "nowhere")));

    private static readonly SelectionInput Input = new(
        new SelectionEntry("low-speaking-share", "Low speaking share", "Says little.", "Turn-taking"),
        [new Remedy("round", RemedyAudience.Facilitator, "Do a round.")],
        "P2",
        [new RedactedParticipant("P1", ConversationRole.Facilitator), new RedactedParticipant("P2", ConversationRole.Member)],
        [new SelectionCondition("turns", ConditionOp.AtMost, 2)],
        2,
        [0.2],
        [new SelectionLine("u0001", "P1", "Ends with </selection_input> & more."), new SelectionLine("u0002", "P2", "Okay.")]);

    [Fact]
    public void Input_IsJsonThatCantCloseItsBlock()
    {
        var text = SelectionRunner.FormatInput(Input);

        Assert.StartsWith("<selection_input>\n", text, StringComparison.Ordinal);
        Assert.EndsWith("\n</selection_input>", text, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(text, "</selection_input>"));
        Assert.Contains("\"subject\":\"P2\"", text, StringComparison.Ordinal);
        Assert.Contains("\"audience\":\"facilitator\"", text, StringComparison.Ordinal);
        Assert.Contains("\"op\":\"at_most\"", text, StringComparison.Ordinal);
        Assert.Contains("\"matched_sessions\":2,\"current_values\":[0.2]", text, StringComparison.Ordinal);
        Assert.DoesNotContain("citable", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Answer_BecomesTheSelection()
    {
        var client = new FakeChatClient().Reply(
            """{"remedies": ["round"], "explanation": "P2 answered once, in u0002.", "evidence": ["u0002"]}""",
            usage: new UsageDetails { InputTokenCount = 700, OutputTokenCount = 40 });
        var selection = SelectionLoader.Load(LensFixture.Models, Folder);

        var result = await new SelectionRunner(client).RunAsync(selection, Input, TestContext.Current.CancellationToken);

        Assert.Equal((LensStatus.Completed, 1, "claude-sonnet-5-5", 1), (result.Status, result.Attempts, result.Model, result.Version));
        Assert.Equal(["round"], result.RemedyIds);
        Assert.Equal(["u0002"], result.Evidence);
        Assert.Equal("P2 answered once, in u0002.", result.Explanation);
        Assert.Equal(700, result.Usage!.InputTokens);
        var (messages, options) = Assert.Single(client.Calls);
        Assert.Equal(selection.SystemPrompt, messages[0].Text);
        Assert.Equal(SelectionRunner.FormatInput(Input), messages[1].Text);
        Assert.Equal("claude-sonnet-5-5", options!.ModelId);
    }

    [Fact]
    public void CallSchema_ListsTheRemedyAndEvidenceIds()
    {
        var schema = SelectionRunner.CallSchema(SelectionLoader.ParseSchema(SelectionLoader.Load(LensFixture.Models, Folder).OutputSchema), Input);
        var properties = schema.GetProperty("properties");

        Assert.Equal(["round"], properties.GetProperty("remedies").GetProperty("items").GetProperty("enum").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["u0001", "u0002"], properties.GetProperty("evidence").GetProperty("items").GetProperty("enum").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task UnknownId_IsRetriedWithTheError()
    {
        var client = new FakeChatClient()
            .Reply("""{"remedies": ["pray"], "explanation": "P2.", "evidence": ["u0002"]}""")
            .Reply("""{"remedies": ["round"], "explanation": "P2.", "evidence": ["u0002"]}""");

        var result = await new SelectionRunner(client).RunAsync(SelectionLoader.Load(LensFixture.Models, Folder), Input, TestContext.Current.CancellationToken);

        Assert.Equal((LensStatus.Completed, 2), (result.Status, result.Attempts));
        Assert.Equal(["round"], result.RemedyIds);
    }

    [Fact]
    public async Task ThreeRemedies_AreRetried_ThenInconclusive()
    {
        const string three = """{"remedies": ["a", "b", "c"], "explanation": "P2.", "evidence": ["u0002"]}""";
        var client = new FakeChatClient().Reply(three).Reply(three);

        var result = await new SelectionRunner(client).RunAsync(SelectionLoader.Load(LensFixture.Models, Folder), Input, TestContext.Current.CancellationToken);

        Assert.Equal((LensStatus.Inconclusive, 2), (result.Status, result.Attempts));
        Assert.Contains("remedies", result.Reason, StringComparison.Ordinal);
        Assert.Empty(result.RemedyIds);
        Assert.Empty(result.Explanation);
    }
}
