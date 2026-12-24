using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.AI;

namespace Huddlefield.Llm;

/// <summary>
/// Opts every call into server-side refusal fallback (<c>fallbacks: "default"</c>), so a policy decline is
/// re-served by the model's default fallback inside the same call. Claude API only.
/// </summary>
/// <remarks>
/// <see cref="ChatOptions"/> has no field for this, so it goes through the raw beta request. Values set on the
/// raw request win over <see cref="ChatOptions"/>, and model and max_tokens are required there, so both are
/// copied from the options. A call must name its model; there is no hard-coded default.
/// </remarks>
internal sealed class RefusalFallbackChatClient(IChatClient innerClient) : DelegatingChatClient(innerClient)
{
    private const string FallbackBeta = "server-side-fallback-2026-07-01";

    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        base.GetResponseAsync(messages, WithFallback(options), cancellationToken);

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        base.GetStreamingResponseAsync(messages, WithFallback(options), cancellationToken);

    private static ChatOptions WithFallback(ChatOptions? options)
    {
        var result = options?.Clone() ?? new ChatOptions();
        var model = result.ModelId
            ?? throw new ArgumentException("ChatOptions.ModelId is required: a lens names its model from lenses/models.json.", nameof(options));
        var maxTokens = result.MaxOutputTokens ?? ChatClientFactory.DefaultMaxOutputTokens;
        result.RawRepresentationFactory = _ => new MessageCreateParams
        {
            Model = model,
            MaxTokens = maxTokens,
            Messages = [],
            Fallbacks = new Default(),
            Betas = [FallbackBeta],
        };
        return result;
    }
}
