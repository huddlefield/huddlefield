using System.IO.Pipelines;
using Huddlefield.Core;
using Huddlefield.Mcp;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Huddlefield.Cli;

/// <summary>
/// The Huddlefield MCP server running inside this process, for <c>huddlefield ask</c> (ADR 0019): the same read-only server
/// and consent checks every Claude app gets, reached through the protocol, over pipes in memory. Only the consent form it
/// asks for is later: the first that describes <c>ask</c> (ADR 0020).
/// </summary>
internal sealed class SessionTools : IAsyncDisposable
{
    /// <summary>The tools the server must offer, no more and no fewer: a new one (a paid <c>run_lens</c>, say) reaches the
    /// model only once this list and ADR 0013 change.</summary>
    private static readonly string[] Expected = ["compare_sessions", "get_findings", "get_session_metrics", "list_sessions"];

    private readonly CancellationTokenSource _stop = new();
    private Task _serving = Task.CompletedTask;
    private McpClient? _client;

    private SessionTools()
    {
    }

    public IReadOnlyList<AIFunction> Tools { get; private set; } = [];

    /// <exception cref="InvalidOperationException">The server can't be reached or its tools aren't the expected ones; the
    /// message is for the coach.</exception>
    public static async Task<SessionTools> StartAsync(
        string databasePath, string team, IReadOnlyList<LensDefinition> lenses, CancellationToken cancellationToken)
    {
        var session = new SessionTools();
        try
        {
            var toServer = new Pipe();
            var toClient = new Pipe();
            session._serving = session.ServeAsync(databasePath, team, lenses, toServer.Reader, toClient.Writer);
            session._client = await McpClient.CreateAsync(
                new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()), cancellationToken: cancellationToken).ConfigureAwait(false);
            var offered = await session._client.ListToolsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            RequireExpected(offered.Select(t => t.Name));
            session.Tools = [.. offered.Select(t => new SessionTool(t))];
            return session;
        }
        catch (Exception ex)
        {
            await session.DisposeAsync().ConfigureAwait(false);
            if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested || ex is InvalidOperationException { InnerException: null })
            {
                throw;
            }

            throw new InvalidOperationException("The Huddlefield session tools could not be started.", ex);
        }
    }

    /// <exception cref="InvalidOperationException"><paramref name="offered"/> isn't exactly the expected set.</exception>
    internal static void RequireExpected(IEnumerable<string> offered)
    {
        if (!offered.Order(StringComparer.Ordinal).SequenceEqual(Expected, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("The Huddlefield server doesn't offer exactly the tools ask expects, so nothing was sent.");
        }
    }

    // However the server ends, the client's stream ends too, so a waiting call fails instead of hanging.
    private async Task ServeAsync(string databasePath, string team, IReadOnlyList<LensDefinition> lenses, PipeReader input, PipeWriter output)
    {
        try
        {
            // No playbook: it is only served as resources, which ask doesn't read.
            await HuddlefieldServer.RunAsync(
                databasePath, team, lenses, [], ConsentFormVersion.FirstCoveringAsk, input.AsStream(), output.AsStream(), _stop.Token).ConfigureAwait(false);
        }
        finally
        {
            await output.CompleteAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_client is not null)
            {
                await _client.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            await _stop.CancelAsync().ConfigureAwait(false);

            // How the server ended no longer matters: a failure has already ended the client's calls.
            await _serving.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            _stop.Dispose();
        }
    }

    // The server sends each result twice, as text and as structured content; the model needs it once.
    private sealed class SessionTool(McpClientTool tool) : DelegatingAIFunction(tool)
    {
        protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
        {
            var result = await tool.CallAsync(arguments, cancellationToken: cancellationToken).ConfigureAwait(false);
            return string.Concat(result.Content.OfType<TextContentBlock>().Select(t => t.Text));
        }
    }
}
