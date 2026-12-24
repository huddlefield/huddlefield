using Microsoft.Extensions.AI;

namespace Huddlefield.Evals;

/// <summary>
/// An offline <see cref="IChatClient"/> that answers every call with what <paramref name="answer"/> returns: the
/// <c>null</c> and oracle scores, and the tests. It never reaches a model.
/// </summary>
internal sealed class ScriptedChatClient(Func<CancellationToken, Task<ChatResponse>> answer) : IChatClient
{
    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        answer(cancellationToken);

    /// <summary>A client that always gives the same JSON answer, named as coming from <paramref name="modelId"/>.</summary>
    public static ScriptedChatClient Always(string json, string? modelId) =>
        new(_ => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json)) { FinishReason = ChatFinishReason.Stop, ModelId = modelId }));

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
