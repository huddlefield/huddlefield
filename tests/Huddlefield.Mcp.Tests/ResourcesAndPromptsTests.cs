using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Huddlefield.Mcp.Tests;

/// <summary>
/// The lens and playbook catalogue as resources and the <c>debrief</c> prompt (M6 Step 4, ADR 0013): static data with
/// no store read, only the codes part of a lens prompt, and fixed errors that never repeat their input.
/// </summary>
public sealed class ResourcesAndPromptsTests : IAsyncLifetime
{
    private const string Team = "Falcon Squad";
    private const string Name = "Dana Leeworth";

    private readonly string folder = Path.Combine(Path.GetTempPath(), "huddlefield-tests", Guid.NewGuid().ToString("N"));
    private InProcessServer server = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // No store is created: resources and prompts must not need one.
    private string DatabasePath => Path.Combine(folder, "huddlefield.db");

    public async ValueTask InitializeAsync() => server = await InProcessServer.StartAsync(DatabasePath, Team, Token);

    public async ValueTask DisposeAsync()
    {
        await server.DisposeAsync();
        Assert.False(Directory.Exists(folder), "Resources and prompts must not touch the store.");
    }

    public static TheoryData<string> ShippedPrompts() =>
        [.. Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "lenses"), "prompt.md", SearchOption.AllDirectories)
            .Select(f => Path.GetFileName(Path.GetDirectoryName(f))!)
            .Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(ShippedPrompts))]
    public void CodesSection_IsFoundInEveryShippedLens(string lens)
    {
        var prompt = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "lenses", lens, "prompt.md"));

        var section = LensResource.CodesSection(prompt);

        Assert.NotNull(section);
        Assert.StartsWith("## ", section, StringComparison.Ordinal);
        Assert.DoesNotContain("# Role", section, StringComparison.Ordinal);
        Assert.DoesNotContain("# Rules", section, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("# Role\nYou code.\n")]
    [InlineData("# Role\nYou code.\n# Codes\n\n# Rules\n1. x\n")]
    [InlineData("# Codes\n- a: b\n# Rules\n")]
    public void CodesSection_IsNullWithoutASectionAfterRole(string prompt) => Assert.Null(LensResource.CodesSection(prompt));

    [Fact]
    public void CodesSection_EndsAtTheNextHeadingAndIgnoresFencedLines()
    {
        var section = LensResource.CodesSection("# Role\r\nYou code.\r\n\r\n# The codes\r\n- **a**: one\r\n```\r\n# not a heading\r\n```\r\n# Rules\r\n1. x\r\n");

        Assert.Equal("## The codes\n- **a**: one\n```\n# not a heading\n```", section);
    }

    [Theory]
    [InlineData("~~~\n# not a heading\n~~~")]
    [InlineData("  ```\n# not a heading\n  ```")]
    [InlineData("````\n```\n# not a heading\n```\n````")]
    [InlineData("```\n# not a heading\n~~~\n# still not\n```")]
    public void CodesSection_IgnoresHeadingsInEveryFenceKind(string fenced)
    {
        var section = LensResource.CodesSection($"# Role\nYou code.\n# The codes\n- a\n{fenced}\n- b\n# Rules\n1. x\n");

        Assert.Equal($"## The codes\n- a\n{fenced}\n- b", section);
    }

    [Fact]
    public async Task ResourcesList_OffersEveryShippedLensAndPlaybookEntry()
    {
        var resources = await server.Client.ListResourcesAsync(cancellationToken: Token);

        var expected = InProcessServer.ShippedLensDefinitions.Select(l => $"lens://{l.Id}")
            .Concat(InProcessServer.ShippedPlaybook.Select(e => $"playbook://{e.Id}"));
        Assert.Equal(expected.Order(StringComparer.Ordinal), resources.Select(r => r.Uri).Order(StringComparer.Ordinal));
        Assert.All(resources, r =>
        {
            Assert.Equal("text/markdown", r.MimeType);
            Assert.False(string.IsNullOrWhiteSpace(r.Description));
            Assert.StartsWith(r.Uri.StartsWith("lens://", StringComparison.Ordinal) ? "Lens: " : "Playbook: ", r.Title, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task LensResource_GivesTheCodesSourceAndConsentButNotTheInstructions()
    {
        var text = await ReadAsync("lens://action-modes");

        foreach (var code in new[] { "move", "follow", "oppose", "bystand" })
        {
            Assert.Contains($"**{code}**", text, StringComparison.Ordinal);
        }

        Assert.Contains("Kantor, D. (2012)", text, StringComparison.Ordinal);
        Assert.Contains("role_profile", text, StringComparison.Ordinal);
        Assert.Contains("action-modes.unanswered_proposals", text, StringComparison.Ordinal);
        Assert.Contains("never what a person is like", text, StringComparison.Ordinal);
        foreach (var instruction in new[] { "# Role", "# Rules", "# Examples", "# Output", "You code" })
        {
            Assert.DoesNotContain(instruction, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task PlaybookResource_GivesTriggerRemediesAndCheckAsAReference()
    {
        var text = await ReadAsync("playbook://unanswered-proposals");

        Assert.Contains("# Unanswered proposals", text, StringComparison.Ordinal);
        Assert.Contains("`action-modes.unanswered_proposals`", text, StringComparison.Ordinal);
        Assert.Contains("each of the latest 2 meetings", text, StringComparison.Ordinal);
        foreach (var remedy in new[] { "take-up-before-next", "open-proposals-list", "summarise-then-add" })
        {
            Assert.Contains($"`{remedy}`", text, StringComparison.Ordinal);
        }

        Assert.Contains("should decrease; the check is met at", text, StringComparison.Ordinal);
        Assert.Contains("huddlefield analyze", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PersonEntry_DescribesItsMetricCondition()
    {
        var text = await ReadAsync("playbook://low-speaking-share");

        Assert.Contains("`speaking_share_vs_even` at most 0.5", text, StringComparison.Ordinal);
        Assert.Contains("suggestions_about_me", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("lens://nope")]
    [InlineData("lens://Dana Leeworth")]
    [InlineData("playbook://Dana Leeworth")]
    [InlineData("file:///C:/Users/coach/.huddlefield/huddlefield.db")]
    public async Task UnknownResource_GetsOneFixedErrorThatDoesNotEchoTheUri(string uri)
    {
        var error = await Assert.ThrowsAsync<McpProtocolException>(() => server.Client.ReadResourceAsync(uri, cancellationToken: Token).AsTask());

        Assert.Equal(McpErrorCode.ResourceNotFound, error.ErrorCode);
        Assert.Contains(HuddlefieldServer.UnknownResourceMessage, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Name, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("nope", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("huddlefield.db", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PromptsList_OffersOnlyTheDebriefWithARequiredSessionId()
    {
        var prompt = Assert.Single(await server.Client.ListPromptsAsync(cancellationToken: Token));

        Assert.Equal(DebriefPrompt.Name, prompt.Name);
        var argument = Assert.Single(prompt.ProtocolPrompt.Arguments!);
        Assert.Equal("session_id", argument.Name);
        Assert.True(argument.Required);
    }

    [Fact]
    public async Task Debrief_NamesTheToolsResourcesAndRulesForTheSession()
    {
        var id = Guid.NewGuid();

        var result = await server.Client.GetPromptAsync(
            DebriefPrompt.Name, new Dictionary<string, object?> { ["session_id"] = id.ToString("D").ToUpperInvariant() }, cancellationToken: Token);

        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Messages).Content).Text;
        Assert.Equal(Role.User, Assert.Single(result.Messages).Role);
        Assert.Contains(id.ToString("D"), text, StringComparison.Ordinal);
        foreach (var name in new[] { "get_session_metrics", "get_findings", "compare_sessions", "lens://", "playbook://" })
        {
            Assert.Contains(name, text, StringComparison.Ordinal);
        }

        Assert.Contains("never personality", text, StringComparison.Ordinal);
        Assert.Contains("huddlefield analyze", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"session_id":"Dana Leeworth"}""")]
    [InlineData("""{"session_id":42}""")]
    [InlineData("""{}""")]
    [InlineData("""{"session_id":"8c1f3a52-7b9e-4d0a-9f6e-2b1c3d4e5f60","person":"Dana Leeworth"}""")]
    public async Task Debrief_WithBadArguments_GetsOneFixedErrorThatDoesNotEchoThem(string arguments)
    {
        var error = await Assert.ThrowsAsync<McpProtocolException>(() =>
            server.Client.GetPromptAsync(DebriefPrompt.Name, ToolAssert.Arguments(arguments), cancellationToken: Token).AsTask());

        Assert.Equal(McpErrorCode.InvalidParams, error.ErrorCode);
        Assert.Contains(DebriefPrompt.BadArgumentsMessage, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Name, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownPrompt_GetsAFixedErrorThatDoesNotEchoTheName()
    {
        var error = await Assert.ThrowsAsync<McpProtocolException>(() =>
            server.Client.GetPromptAsync(Name, cancellationToken: Token).AsTask());

        Assert.Equal(McpErrorCode.InvalidParams, error.ErrorCode);
        Assert.Contains(HuddlefieldServer.UnknownPromptMessage, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Name, error.Message, StringComparison.Ordinal);
    }

    private async Task<string> ReadAsync(string uri)
    {
        var result = await server.Client.ReadResourceAsync(uri, cancellationToken: Token);
        var contents = Assert.IsType<TextResourceContents>(Assert.Single(result.Contents));
        Assert.Equal(uri, contents.Uri);
        Assert.Equal("text/markdown", contents.MimeType);
        Assert.DoesNotContain(Name, JsonSerializer.Serialize(result), StringComparison.Ordinal);
        return contents.Text;
    }
}
