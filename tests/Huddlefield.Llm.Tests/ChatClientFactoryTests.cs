using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace Huddlefield.Llm.Tests;

public class ChatClientFactoryTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void MissingApiKey_FailsWithTheVariableName(string? apiKey)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => ChatClientFactory.Create(apiKey));

        Assert.Contains("HUDDLEFIELD_ANTHROPIC_API_KEY", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Request_CarriesKeyOptionsAndRefusalFallback()
    {
        // Offline: a stub handler captures the HTTP request the real SDK builds; nothing leaves the machine.
        using var handler = new StubApiHandler();
        using var client = ChatClientFactory.Create("sk-test-key", handler);
        var system = new ChatMessage(ChatRole.System, [LensRunner.CachedText("system prompt")]);
        var schema = JsonDocument.Parse("""{"type":"object","additionalProperties":false,"required":["a"],"properties":{"a":{"type":"string"}}}""").RootElement;
        var options = new ChatOptions
        {
            ModelId = "claude-sonnet-5-5",
            MaxOutputTokens = 1234,
            Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Medium },
            ResponseFormat = ChatResponseFormat.ForJsonSchema(schema, "lens_result"),
        };

        var response = await client.GetResponseAsync([system, new ChatMessage(ChatRole.User, "hi")], options, TestContext.Current.CancellationToken);

        Assert.Equal("{}", response.Text);
        Assert.Equal("sk-test-key", handler.Header("x-api-key"));
        Assert.Contains("server-side-fallback-2026-07-01", handler.Header("anthropic-beta"), StringComparison.Ordinal);
        var body = JsonDocument.Parse(handler.Body).RootElement;
        Assert.Equal("claude-sonnet-5-5", body.GetProperty("model").GetString());
        Assert.Equal(1234, body.GetProperty("max_tokens").GetInt32());
        Assert.Equal("default", body.GetProperty("fallbacks").GetString());
        Assert.Equal("medium", body.GetProperty("output_config").GetProperty("effort").GetString());
        Assert.Equal("json_schema", body.GetProperty("output_config").GetProperty("format").GetProperty("type").GetString());
        Assert.Equal("ephemeral", body.GetProperty("system")[0].GetProperty("cache_control").GetProperty("type").GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheShellCannotRedirectARequestOrAddALogin(bool withFallback)
    {
        // Other tests in this process are unaffected: the factory passes all three explicitly.
        var variables = new Dictionary<string, string>
        {
            ["ANTHROPIC_BASE_URL"] = "https://elsewhere.example",
            ["ANTHROPIC_AUTH_TOKEN"] = "other-token",
            ["ANTHROPIC_API_KEY"] = "other-key",
        };
        var before = variables.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var (name, value) in variables)
            {
                Environment.SetEnvironmentVariable(name, value);
            }

            using var handler = new StubApiHandler();
            using var client = withFallback ? ChatClientFactory.Create("sk-test-key", handler) : ChatClientFactory.CreateWithoutFallback("sk-test-key", handler);
            await client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "hi")], new ChatOptions { ModelId = "claude-haiku-5-5", MaxOutputTokens = 10 }, TestContext.Current.CancellationToken);

            Assert.Equal("api.anthropic.com", handler.Address!.Host);
            Assert.Equal("sk-test-key", handler.Header("x-api-key"));
            Assert.Equal("", handler.Header("Authorization"));
        }
        finally
        {
            foreach (var (name, value) in before)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }

    [Fact]
    public async Task Request_UsesTheDefaultMaxTokensWhenMissing()
    {
        using var handler = new StubApiHandler();
        using var client = ChatClientFactory.Create("sk-test-key", handler);

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], new ChatOptions { ModelId = "claude-haiku-5-5" }, TestContext.Current.CancellationToken);

        var body = JsonDocument.Parse(handler.Body).RootElement;
        Assert.Equal("claude-haiku-5-5", body.GetProperty("model").GetString());
        Assert.Equal(ChatClientFactory.DefaultMaxOutputTokens, body.GetProperty("max_tokens").GetInt32());
    }

    [Fact]
    public async Task Request_WithoutAModel_FailsBeforeAnyCall()
    {
        using var handler = new StubApiHandler();
        using var client = ChatClientFactory.Create("sk-test-key", handler);

        var ex = await Assert.ThrowsAsync<ArgumentException>(
            () => client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("ModelId is required", ex.Message, StringComparison.Ordinal);
        Assert.Equal("", handler.Body);
    }

    [Fact]
    public async Task Response_NamesTheModelThatAnswered()
    {
        // A refusal fallback answers with another model; the response's top-level model says which.
        using var handler = new StubApiHandler("claude-opus-4-8");
        using var client = ChatClientFactory.Create("sk-test-key", handler);

        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], new ChatOptions { ModelId = "claude-opus-5-5" }, TestContext.Current.CancellationToken);

        Assert.Equal("claude-opus-4-8", response.ModelId);
    }

    [Fact]
    public async Task Overloaded_IsRetriedByTheSdk()
    {
        using var handler = new StubApiHandler(steps: (HttpStatusCode)529);
        using var client = ChatClientFactory.Create("sk-test-key", handler);

        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], new ChatOptions { ModelId = "claude-haiku-5-5" }, TestContext.Current.CancellationToken);

        Assert.Equal("{}", response.Text);
        Assert.Equal(2, handler.Requests);
    }

    [Theory]
    [InlineData(529, true)] // overloaded: retried until the retries run out
    [InlineData(401, false)] // key rejected: retrying can't help
    public async Task FailingStatus_IsTriedOnceOrUntilTheRetriesRunOut(int status, bool retried)
    {
        using var handler = new StubApiHandler(steps: [.. Enumerable.Repeat<object>((HttpStatusCode)status, ChatClientFactory.MaxRetries + 1)]);
        using var client = ChatClientFactory.Create("sk-test-key", handler);

        // What the SDK's exception becomes is LensRunner's business (its ApiError theory); here only the tries count.
        await Assert.ThrowsAnyAsync<Exception>(
            () => client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], new ChatOptions { ModelId = "claude-haiku-5-5" }, TestContext.Current.CancellationToken));

        Assert.Equal(retried ? ChatClientFactory.MaxRetries + 1 : 1, handler.Requests);
    }
}
