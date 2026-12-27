using Microsoft.Extensions.AI;

namespace Huddlefield.Llm.Tests;

/// <summary>
/// Returns queued replies in order and records every call, so tests can check what LensRunner sent.
/// </summary>
internal sealed class FakeChatClient : IChatClient
{
    private readonly Queue<(string Text, ChatFinishReason FinishReason, UsageDetails? Usage, string? ModelId, Exception? Error, FunctionCallContent[] Lookups)> _replies = new();

    public List<(List<ChatMessage> Messages, ChatOptions? Options)> Calls { get; } = [];

    public FakeChatClient Reply(string text, ChatFinishReason? finishReason = null, UsageDetails? usage = null, string? modelId = null)
    {
        _replies.Enqueue((text, finishReason ?? ChatFinishReason.Stop, usage, modelId, null, []));
        return this;
    }

    /// <summary>Queues a call that fails, as the SDK fails once its own retries are used up.</summary>
    public FakeChatClient Throw(Exception error)
    {
        _replies.Enqueue(("", ChatFinishReason.Stop, null, null, error, []));
        return this;
    }

    /// <summary>Queues an answer that asks for tools.</summary>
    public FakeChatClient LookUp(UsageDetails? usage, params FunctionCallContent[] lookups)
    {
        _replies.Enqueue(("", ChatFinishReason.ToolCalls, usage, null, null, lookups));
        return this;
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Calls.Add(([.. messages], options));
        var (text, finishReason, usage, modelId, error, lookups) = _replies.Dequeue();
        return error is not null ? Task.FromException<ChatResponse>(error) : Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, lookups.Length > 0 ? [.. lookups] : [new TextContent(text)])) { FinishReason = finishReason, Usage = usage, ModelId = modelId });
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
