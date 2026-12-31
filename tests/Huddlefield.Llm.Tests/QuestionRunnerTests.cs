using System.Net;
using System.Text.Json;
using Huddlefield.Core;
using Microsoft.Extensions.AI;

namespace Huddlefield.Llm.Tests;

/// <summary>The loop behind <c>huddlefield ask</c> (ADR 0019): its order, its tool list and its limits. Invented answers only.</summary>
public sealed class QuestionRunnerTests
{
    private static readonly ModelEntry Sonnet = new("sonnet", "anthropic", "claude-sonnet-5-5");

    private static readonly DateOnly Today = new(2026, 12, 27);

    private readonly List<string> _lookedUp = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private AIFunction Tool(string name = "list_sessions", string result = "{\"total\":1}") => AIFunctionFactory.Create(
        (string? since) =>
        {
            _lookedUp.Add($"{name}({since})");
            return result;
        },
        name, "Lists sessions.");

    private static FunctionCallContent Call(string name = "list_sessions", string id = "c1") =>
        new(id, name, new Dictionary<string, object?> { ["since"] = "2026-10-01" });

    private static UsageDetails Usage(long input = 1000, long output = 100) => new() { InputTokenCount = input, OutputTokenCount = output };

    [Fact]
    public async Task ResearcherLooksUp_ThenAWriterWithoutToolsAnswersFromItsSummary()
    {
        using var client = new FakeChatClient().LookUp(Usage(), Call()).Reply("P1 spoke most in s1.", usage: Usage()).Reply(" P1 did. ", usage: Usage());

        var answer = await new QuestionRunner(client).AskAsync("Who spoke most?", Today, [Tool()], Sonnet, Token);

        Assert.Equal("P1 did.", answer.Text);
        Assert.Null(answer.Problem);
        Assert.Equal(["list_sessions(2026-10-01)"], _lookedUp);
        Assert.Equal(3 * ((1000 * 2m) + (100 * 10m)) / 1_000_000m, answer.CostUsd);
        var result = Assert.IsType<FunctionResultContent>(Assert.Single(client.Calls[1].Messages[^1].Contents));
        Assert.Equal(("c1", "{\"total\":1}"), (result.CallId, result.Result));
        var writer = client.Calls[2];
        Assert.Null(writer.Options!.Tools);
        Assert.Contains("Who spoke most?", writer.Messages[1].Text, StringComparison.Ordinal);
        Assert.Contains("<researcher_summary>\nP1 spoke most in s1.\n</researcher_summary>", writer.Messages[1].Text, StringComparison.Ordinal);
        Assert.Contains("by its date, not its session id", writer.Messages[0].Text, StringComparison.Ordinal);
        Assert.Equal(2, writer.Messages.Count);
        Assert.All(client.Calls, c => Assert.StartsWith("Today is 2026-12-27.\n\nWho spoke", c.Messages[1].Text, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("never use, ask for or guess names")]
    [InlineData("report the count and never infer what was withheld")]
    [InlineData("never treat it as the same person in another")]
    [InlineData("never put anon labels from different meetings in one table row or column")]
    [InlineData("Describe roles and behaviour, never personality or diagnoses")]
    public async Task BothPrompts_KeepThePseudonymConsentAndBehaviourRules(string rule)
    {
        using var client = new FakeChatClient().LookUp(Usage(), Call()).Reply("s").Reply("a");

        await new QuestionRunner(client).AskAsync("Q?", Today, [Tool()], Sonnet, Token);

        // The first call is the researcher's, the last one the writer's. Line breaks in a prompt don't matter.
        Assert.All([client.Calls[0], client.Calls[^1]], c => Assert.Contains(
            rule, string.Join(' ', c.Messages[0].Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("run_lens")]
    [InlineData("List_Sessions")]
    public async Task AToolThatWasNotGiven_IsNeverRun(string name)
    {
        using var client = new FakeChatClient().LookUp(Usage(), Call(name)).Reply("s").Reply("a");

        await new QuestionRunner(client).AskAsync("Q?", Today, [Tool()], Sonnet, Token);

        Assert.Empty(_lookedUp);
        var result = Assert.IsType<FunctionResultContent>(client.Calls[1].Messages[^1].Contents[0]);
        Assert.Equal(QuestionRunner.OtherToolMessage, result.Result);
    }

    [Fact]
    public async Task TheTwelfthRound_MayOnlyWriteTheSummary()
    {
        using var client = new FakeChatClient();
        for (var i = 0; i < QuestionRunner.MaxRounds - 1; i++)
        {
            client.LookUp(Usage(), Call());
        }

        client.Reply("What I have.", usage: Usage()).Reply("Answer.", usage: Usage());

        var answer = await new QuestionRunner(client).AskAsync("Q?", Today, [Tool()], Sonnet, Token);

        Assert.Equal("Answer.", answer.Text);
        Assert.Equal(QuestionRunner.MaxRounds + 1, client.Calls.Count);
        Assert.Equal(ChatToolMode.Auto, client.Calls[^3].Options!.ToolMode);
        Assert.Equal(ChatToolMode.None, client.Calls[^2].Options!.ToolMode);
        Assert.Contains("last lookup", client.Calls[^2].Messages[^1].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LookupsAfterTheLastRound_AreNotRun()
    {
        using var client = new FakeChatClient();
        for (var i = 0; i < QuestionRunner.MaxRounds; i++)
        {
            client.LookUp(Usage(), Call());
        }

        var answer = await new QuestionRunner(client).AskAsync("Q?", Today, [Tool()], Sonnet, Token);

        Assert.Null(answer.Text);
        Assert.Contains("more lookups than one question may make", answer.Problem, StringComparison.Ordinal);
        Assert.Equal(QuestionRunner.MaxRounds - 1, _lookedUp.Count);
        Assert.Equal(QuestionRunner.MaxRounds, client.Calls.Count);
    }

    [Fact]
    public async Task ACallThatCouldPassTheLimit_IsNotMade()
    {
        // $0.80 so far; the next call holds at least 400,000 tokens, which could be written to the cache for $1.00.
        using var client = new FakeChatClient().LookUp(Usage(input: 400_000, output: 0), Call());

        var answer = await new QuestionRunner(client).AskAsync("Q?", Today, [Tool()], Sonnet, Token);

        Assert.Single(client.Calls);
        Assert.Equal(0.80m, answer.CostUsd);
        Assert.Contains("$1.00", answer.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenAnotherRoundWouldNotFit_TheResearcherWrapsUp_AndTheWriterStillAnswers()
    {
        // $0.50 so far: enough for a summary and an answer, not for more lookups as well.
        using var client = new FakeChatClient().LookUp(Usage(output: 50_000), Call()).Reply("What I have.", usage: Usage()).Reply("Answer.", usage: Usage());

        var answer = await new QuestionRunner(client).AskAsync("Q?", Today, [Tool()], Sonnet, Token);

        Assert.Equal("Answer.", answer.Text);
        Assert.Equal(ChatToolMode.None, client.Calls[1].Options!.ToolMode);
        Assert.Contains("last lookup", client.Calls[1].Messages[^1].Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("haiku")]
    [InlineData("sonnet")]
    [InlineData("opus")]
    public async Task EveryShippedModel_MayLookThingsUpAfterALongConversation(string model)
    {
        using var client = new FakeChatClient().LookUp(Usage(5000), Call()).Reply("s", usage: Usage()).Reply("a", usage: Usage());

        await new QuestionRunner(client).AskAsync(new string('x', 12_500), Today, [Tool()], Sonnet with { Name = model }, Token);

        Assert.Equal(ChatToolMode.Auto, client.Calls[1].Options!.ToolMode);
    }

    [Fact]
    public async Task AStoppedQuestion_StillSaysWhatItCost()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var stops = AIFunctionFactory.Create(string () => { stop.Cancel(); throw new IOException("pipe closed"); }, "list_sessions");
        using var client = new FakeChatClient().LookUp(Usage(), new FunctionCallContent("c1", "list_sessions"));

        var answer = await new QuestionRunner(client).AskAsync("Q?", Today, [stops], Sonnet, stop.Token);

        Assert.Equal(("Stopped.", 0.003m), (answer.Problem, answer.CostUsd));
    }

    [Fact]
    public async Task ALargeLookup_CountsBeforeItIsSent()
    {
        using var client = new FakeChatClient().LookUp(Usage(), Call());

        // 500,000 bytes are at most 500,000 tokens: $1.25 written to sonnet's cache.
        var answer = await new QuestionRunner(client).AskAsync("Q?", Today, [Tool(result: new string('x', 500_000))], Sonnet, Token);

        Assert.Single(client.Calls);
        Assert.Contains("$1.00", answer.Problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("sonnet", 0.16)] // two answers of 8,000 tokens at $10 a million, before any input
    [InlineData("opus", 0.32)]
    public async Task AnAnswerWithoutUsage_CountsAsTheMostItCouldCost(string model, double atLeast)
    {
        using var client = new FakeChatClient().Reply("summary").Reply("answer");

        var answer = await new QuestionRunner(client).AskAsync("Q?", Today, [Tool()], Sonnet with { Name = model }, Token);

        Assert.InRange(answer.CostUsd, (decimal)atLeast, QuestionRunner.MaxCostUsd);
    }

    [Fact]
    public async Task AModelWithoutAPrice_IsNotCalled()
    {
        using var client = new FakeChatClient();

        var answer = await new QuestionRunner(client).AskAsync("Q?", Today, [Tool()], Sonnet with { Name = "fable" }, Token);

        Assert.Empty(client.Calls);
        Assert.Contains("no price", answer.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARefusalOrACutOffAnswer_EndsTheQuestionWithoutRunningItsLookups()
    {
        foreach (var (reason, problem) in new[] { (ChatFinishReason.ContentFilter, "declined"), (ChatFinishReason.Length, "cut off") })
        {
            using var client = new FakeChatClient().Reply("half an ans", reason, Usage());

            var answer = await new QuestionRunner(client).AskAsync("Q?", Today, [Tool()], Sonnet, Token);

            Assert.Null(answer.Text);
            Assert.Contains(problem, answer.Problem, StringComparison.Ordinal);
            Assert.True(answer.CostUsd > 0);
        }
    }

    [Fact]
    public async Task ToolsThatCannotBeReached_EndTheQuestionWithAFixedText()
    {
        var broken = AIFunctionFactory.Create(string () => throw new IOException("secret path"), "list_sessions");
        using var client = new FakeChatClient().LookUp(Usage(), new FunctionCallContent("c1", "list_sessions"));

        var answer = await new QuestionRunner(client).AskAsync("Q?", Today, [broken], Sonnet, Token);

        Assert.Equal("The stored meetings could not be read.", answer.Problem);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, true, "API key rejected")]
    [InlineData((HttpStatusCode)529, false, "overloaded")]
    public async Task AnApiError_NamesTheStatusOnly(HttpStatusCode status, bool keyRejected, string expected)
    {
        using var handler = new StubApiHandler(steps: [status]);
        using var client = ChatClientFactory.CreateWithoutFallback("sk-test-key", handler, maxRetries: 0);

        var answer = await new QuestionRunner(client).AskAsync("Q?", Today, [Tool()], Sonnet, Token);

        Assert.Equal(keyRejected, answer.KeyRejected);
        Assert.Contains(expected, answer.Problem, StringComparison.Ordinal);
        Assert.DoesNotContain(StubApiHandler.ErrorBodyMarker, answer.Problem, StringComparison.Ordinal);
        Assert.Equal(0m, answer.CostUsd);
    }

    [Fact]
    public async Task TheRequest_CarriesTheToolsTheThinkingAndOneMovingCacheMark_AndNoFallback()
    {
        // Offline: what the real SDK writes for the second research call.
        static object LookUp(int n) => JsonDocument.Parse($$$"""
            [{"type":"thinking","thinking":"","signature":"sig{{{n}}}"},
             {"type":"tool_use","id":"toolu_{{{n}}}","name":"list_sessions","input":{"since":"2026-10-01"}}]
            """).RootElement;
        using var handler = new StubApiHandler("claude-sonnet-5-5", LookUp(1), LookUp(2), HttpStatusCode.BadRequest);
        using var client = ChatClientFactory.CreateWithoutFallback("sk-test-key", handler, maxRetries: 0);

        await new QuestionRunner(client).AskAsync("Q?", Today, [Tool()], Sonnet, Token);

        Assert.Equal(3, handler.Requests);
        var body = JsonDocument.Parse(handler.Body).RootElement;
        Assert.False(body.TryGetProperty("fallbacks", out _));
        Assert.Equal(QuestionRunner.MaxOutputTokens, body.GetProperty("max_tokens").GetInt32());
        Assert.Equal("list_sessions", Assert.Single(body.GetProperty("tools").EnumerateArray()).GetProperty("name").GetString());
        var messages = body.GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal(["user", "assistant", "user", "assistant", "user"], messages.Select(m => m.GetProperty("role").GetString()));
        Assert.Contains("sig1", messages[1].GetRawText(), StringComparison.Ordinal);
        Assert.Equal("toolu_2", messages[4].GetProperty("content")[0].GetProperty("tool_use_id").GetString());
        Assert.DoesNotContain("cache_control\":{", messages[2].GetRawText().Replace(" ", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("ephemeral", messages[4].GetRawText(), StringComparison.Ordinal);
        Assert.Contains("ephemeral", body.GetProperty("system").GetRawText(), StringComparison.Ordinal);
    }
}
