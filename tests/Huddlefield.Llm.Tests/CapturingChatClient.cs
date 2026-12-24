using Microsoft.Extensions.AI;

namespace Huddlefield.Llm.Tests;

/// <summary>
/// Passes calls through to the real client and keeps the last raw answer text, which is what a fixture's
/// recorded.json holds and what the offline contract test replays.
/// </summary>
internal sealed class CapturingChatClient(IChatClient innerClient) : DelegatingChatClient(innerClient)
{
    public string? LastText { get; private set; }

    public int Calls { get; private set; }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        Calls++;
        LastText = response.Text;
        return response;
    }
}
