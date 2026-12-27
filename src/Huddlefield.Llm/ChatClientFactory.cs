using Anthropic;
using Anthropic.Core;
using Microsoft.Extensions.AI;

namespace Huddlefield.Llm;

/// <summary>
/// Creates the <see cref="IChatClient"/> for the Claude API. The key comes only from the
/// <c>HUDDLEFIELD_ANTHROPIC_API_KEY</c> environment variable, kept apart from <c>ANTHROPIC_API_KEY</c>
/// so Claude Code stays on the subscription.
/// </summary>
public static class ChatClientFactory
{
    public const string ApiKeyVariable = "HUDDLEFIELD_ANTHROPIC_API_KEY";

    /// <summary>Non-streaming ceiling that stays within the SDK's HTTP timeout.</summary>
    public const int DefaultMaxOutputTokens = 16000;

    /// <summary>Retries the SDK makes after a 408, 409, 429, 5xx (529 overloaded included), connection error or
    /// timeout, with its exponential backoff and the API's retry instructions. A lens call that still fails is
    /// <see cref="Core.LensStatus.Failed"/>.</summary>
    public const int MaxRetries = 3;

    /// <summary>Time limit for one HTTP attempt: the 10 minutes <see cref="DefaultMaxOutputTokens"/> is sized for, so a
    /// slow but healthy answer (about 450 s for 16k tokens at the SDK's non-streaming estimate) isn't cut off and paid
    /// for again. With <see cref="MaxRetries"/> a hung call gives up after about 40 minutes.</summary>
    public static readonly TimeSpan AttemptTimeout = TimeSpan.FromMinutes(10);

    public static IChatClient Create() => Create(Environment.GetEnvironmentVariable(ApiKeyVariable));

    /// <summary>For <see cref="QuestionRunner"/>: a declined call stays declined. A fallback model bills at its own price
    /// and the answer's usage leaves out the declined attempt, so the cost cap couldn't count either.</summary>
    public static IChatClient CreateWithoutFallback() => CreateWithoutFallback(Environment.GetEnvironmentVariable(ApiKeyVariable));

    internal static IChatClient CreateWithoutFallback(string? apiKey, HttpMessageHandler? handler = null, int maxRetries = MaxRetries) =>
        Client(apiKey, handler, maxRetries).AsIChatClient();

    // The beta client is needed for server-side refusal fallback; see RefusalFallbackChatClient. No default model:
    // every call names one from lenses/models.json.
    internal static IChatClient Create(string? apiKey, HttpMessageHandler? handler = null, int maxRetries = MaxRetries) =>
        new RefusalFallbackChatClient(Client(apiKey, handler, maxRetries).Beta.AsIChatClient());

    private static AnthropicClient Client(string? apiKey, HttpMessageHandler? handler, int maxRetries)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException(
                $"No API key: set the {ApiKeyVariable} user environment variable to an Anthropic API key.");
        }

        // The key, address and token are passed explicitly, so nothing in the coach's shell (ANTHROPIC_API_KEY, _BASE_URL,
        // _AUTH_TOKEN, a CLI profile) can take over or send the text elsewhere.
        // The handler and retry count are test seams: requests are captured offline, and a test of what a failure
        // becomes needn't wait through the SDK's backoff.
        var options = new ClientOptions
        {
            ApiKey = apiKey,
            AuthToken = null,
            BaseUrl = EnvironmentUrl.Production,
            MaxRetries = maxRetries,
            Timeout = AttemptTimeout,
        };
        return new AnthropicClient(handler is null ? options : options with { HttpClient = new HttpClient(handler) });
    }
}
