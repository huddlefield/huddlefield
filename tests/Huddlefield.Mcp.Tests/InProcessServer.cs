using System.IO.Pipelines;
using Huddlefield.Core;
using Huddlefield.Llm;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Huddlefield.Mcp.Tests;

/// <summary>The server on in-memory pipes with the SDK's own client: what Claude Desktop sees, without a process.</summary>
internal sealed class InProcessServer : IAsyncDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly Pipe clientToServer = new();
    private readonly Pipe serverToClient = new();
    private Task running = Task.CompletedTask;

    public McpClient Client { get; private set; } = null!;

    // Static initializers run in textual order: the scopes and the playbook need the lenses.

    /// <summary>The shipped lenses, read by the loader <c>huddlefield mcp</c> uses.</summary>
    public static IReadOnlyList<LensDefinition> ShippedLensDefinitions { get; } = LoadLenses();

    /// <summary>The shipped lenses' consent scopes (lenses/*/lens.json).</summary>
    public static IReadOnlyDictionary<string, ConsentScope> ShippedLenses { get; } =
        ShippedLensDefinitions.ToDictionary(l => l.Id, l => l.ConsentScope, StringComparer.Ordinal);

    /// <summary>The shipped playbook, read by the loader <c>huddlefield mcp</c> uses.</summary>
    public static IReadOnlyList<PlaybookEntry> ShippedPlaybook { get; } =
        PlaybookLoader.Load(Path.Combine(AppContext.BaseDirectory, "playbook"), [.. ShippedLensDefinitions]);

    /// <param name="lensScopes">Lenses by id and scope, without prompts (so without resources) and without the playbook
    /// (its entries name shipped lenses, a set the CLI's loader would refuse otherwise); null for the shipped lenses and playbook.</param>
    public static async Task<InProcessServer> StartAsync(
        string databasePath, string team, CancellationToken cancellationToken, IReadOnlyDictionary<string, ConsentScope>? lensScopes = null,
        int firstConsentForm = ConsentFormVersion.FirstCoveringClaudeApp)
    {
        var lenses = lensScopes is null
            ? ShippedLensDefinitions
            : [.. lensScopes.Select(l => new LensDefinition(l.Key, "model", "medium", "", "{}", LensRequirements.None, l.Key, [], l.Value, 1))];
        var playbook = lensScopes is null ? ShippedPlaybook : [];
        var server = new InProcessServer();
        server.running = HuddlefieldServer.RunAsync(
            databasePath, team, lenses, playbook, firstConsentForm, server.clientToServer.Reader.AsStream(), server.serverToClient.Writer.AsStream(), server.stop.Token);
        try
        {
            server.Client = await McpClient.CreateAsync(
                new StreamClientTransport(server.clientToServer.Writer.AsStream(), server.serverToClient.Reader.AsStream()),
                cancellationToken: cancellationToken);
        }
        catch
        {
            // A failed handshake must not leave the server running on open pipes (and the store's file locked).
            await server.DisposeAsync();
            throw;
        }

        return server;
    }

    private static IReadOnlyList<LensDefinition> LoadLenses()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "lenses");
        var (lenses, skipped) = LensLoader.LoadAll(ModelCatalog.Load(root), root);
        return skipped.Count == 0 ? lenses : throw new InvalidOperationException($"A shipped lens didn't load: {skipped[0].Error.Message}");
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (Client is not null)
            {
                await Client.DisposeAsync();
            }
        }
        finally
        {
            await stop.CancelAsync();
            try
            {
                await running;
            }
            catch (OperationCanceledException)
            {
            }

            stop.Dispose();
        }
    }
}
