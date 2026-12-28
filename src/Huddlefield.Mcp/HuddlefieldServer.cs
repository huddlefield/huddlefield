using System.Reflection;
using System.Text.Json;
using Huddlefield.Core;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Huddlefield.Mcp;

/// <summary>
/// The Huddlefield MCP server (ADR 0013): one workspace, a read-only store, free read-only tools. Everything a tool
/// returns goes to a model, so results hold pseudonyms and codes only, and errors hold fixed texts only.
/// </summary>
public static class HuddlefieldServer
{
    /// <summary>The name clients see; it never includes the team.</summary>
    public const string Name = "huddlefield";

    internal const string UnknownToolMessage = "There is no such tool; call tools/list to see the tools.";

    internal const string UnknownResourceMessage = "There is no such resource; call resources/list to see the resources.";

    internal const string UnknownPromptMessage = "There is no such prompt; call prompts/list to see the prompts.";

    private const string Markdown = "text/markdown";

    private delegate Task<CallToolResult> ToolCall(
        WorkspaceReader reader, IDictionary<string, JsonElement>? arguments, CancellationToken cancellationToken);

    // Every tool the server offers, in the order tools/list shows them. get_findings needs the lens scopes read at
    // startup, so the list is built per server.
    private static (Tool Definition, ToolCall Call)[] Tools(IReadOnlyDictionary<string, ConsentScope> lensScopes) =>
    [
        (ListSessionsTool.Definition, ListSessionsTool.CallAsync),
        (GetSessionMetricsTool.Definition, GetSessionMetricsTool.CallAsync),
        (GetFindingsTool.Definition([.. lensScopes.Keys]), (reader, arguments, token) => GetFindingsTool.CallAsync(reader, lensScopes, arguments, token)),
        (CompareSessionsTool.Definition, CompareSessionsTool.CallAsync),
    ];

    /// <summary>
    /// Serves MCP over <paramref name="input"/> and <paramref name="output"/> (stdin and stdout in production) until
    /// the input ends or <paramref name="cancellationToken"/> fires. Nothing else may write to <paramref name="output"/>.
    /// </summary>
    /// <param name="lenses">The shipped lenses, loaded at startup. Their <c>consent_scope</c> decides which findings
    /// <c>get_findings</c> shows; findings and patterns of a lens not here are never shown (fail closed). A lens whose
    /// prompt has a codes section is also served as <c>lens://&lt;id&gt;</c>.</param>
    /// <param name="playbook">The shipped playbook entries, served as <c>playbook://&lt;id&gt;</c>; empty for none.</param>
    /// <param name="firstConsentForm">The first consent form that describes the client being served
    /// (<see cref="ConsentFormVersion"/>); records on an earlier one grant nothing.</param>
    public static async Task RunAsync(
        string databasePath, string team, IReadOnlyList<LensDefinition> lenses, IReadOnlyList<PlaybookEntry> playbook,
        int firstConsentForm, Stream input, Stream output, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(team);
        ArgumentNullException.ThrowIfNull(lenses);
        ArgumentNullException.ThrowIfNull(playbook);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);

        // No logging: SDK log lines can carry arguments, and stdout is the protocol.
        var transport = new StreamServerTransport(input, output, Name, NullLoggerFactory.Instance);
        await using var server = McpServer.Create(
            transport, Options(new WorkspaceReader(databasePath, team, firstConsentForm), lenses, playbook), NullLoggerFactory.Instance);
        await server.RunAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The lens and playbook catalogue, rendered once at startup: static data that names no meeting or person, so
    /// reading it needs no store and no consent check. Keyed by URI.
    /// </summary>
    private static Dictionary<string, (Resource Resource, string Text)> Resources(
        IReadOnlyList<LensDefinition> lenses, IReadOnlyList<PlaybookEntry> playbook)
    {
        var resources = new Dictionary<string, (Resource, string)>(StringComparer.Ordinal);
        foreach (var lens in lenses.OrderBy(l => l.Id, StringComparer.Ordinal))
        {
            if (LensResource.Render(lens) is { } text)
            {
                resources[LensResource.Uri(lens)] = (
                    Describe(LensResource.Uri(lens), lens.Id, $"Lens: {lens.Id}", LensResource.Description(lens)), text);
            }
        }

        foreach (var entry in playbook.OrderBy(e => e.Id, StringComparer.Ordinal))
        {
            resources[PlaybookResource.Uri(entry)] = (
                Describe(PlaybookResource.Uri(entry), entry.Id, $"Playbook: {entry.Name}", PlaybookResource.Description(entry)),
                PlaybookResource.Render(entry));
        }

        return resources;
    }

    // The title tells a lens and a playbook entry with the same id apart in a client's picker.
    private static Resource Describe(string uri, string name, string title, string description) =>
        new() { Uri = uri, Name = name, Title = title, Description = description, MimeType = Markdown };

    /// <summary>
    /// Sent once at initialize (static text, no store read). The M6 Step 5 try-out showed models taking the user for a
    /// team member ("ask your coach"); this says who the user is and how pseudonyms map to people.
    /// </summary>
    internal const string Instructions =
        "Huddlefield holds one team's stored meetings, analysed by the coach with the huddlefield CLI. The user is that coach. "
        + "People appear only as workspace pseudonyms (P1, P2…) or per-result anon labels; no tool takes or returns names. "
        + "When the user names someone, ask for the pseudonym: the coach looks it up locally with "
        + "`huddlefield people list --team <team>`. Don't guess a mapping. No tool returns transcript text. "
        + "A meeting, finding or point left out for consent is counted, never named: say that, and don't infer who. "
        + "Describe turn-taking and conversational acts, never personality, ability or diagnoses.";

    private static McpServerOptions Options(
        WorkspaceReader reader, IReadOnlyList<LensDefinition> lenses, IReadOnlyList<PlaybookEntry> playbook)
    {
        // A copy, so a caller changing its list later can't widen what is shown.
        var scopes = lenses.ToDictionary(l => l.Id, l => l.ConsentScope, StringComparer.Ordinal);
        var tools = Tools(scopes);
        var calls = tools.ToDictionary(t => t.Definition.Name, t => t.Call, StringComparer.Ordinal);
        var resources = Resources(lenses, playbook);
        return new()
        {
            ServerInfo = new Implementation
            {
                Name = Name,
                Version = typeof(HuddlefieldServer).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0",
            },
            ServerInstructions = Instructions,
            Handlers = new McpServerHandlers
            {
                ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult { Tools = [.. tools.Select(t => t.Definition)] }),
                CallToolHandler = (request, cancellationToken) => CallAsync(reader, calls, request.Params, cancellationToken),
                ListResourcesHandler = (_, _) => ValueTask.FromResult(new ListResourcesResult { Resources = [.. resources.Values.Select(r => r.Resource)] }),
                ReadResourceHandler = (request, _) => ValueTask.FromResult(Read(resources, request.Params?.Uri)),
                ListPromptsHandler = (_, _) => ValueTask.FromResult(new ListPromptsResult { Prompts = [DebriefPrompt.Definition] }),
                GetPromptHandler = (request, _) => ValueTask.FromResult(request.Params?.Name == DebriefPrompt.Name
                    ? DebriefPrompt.Get(request.Params.Arguments)
                    : throw new McpProtocolException(UnknownPromptMessage, McpErrorCode.InvalidParams)),
            },
        };
    }

    // An unknown URI is a protocol error (the spec's resource not found) with a fixed message: the URI came from the
    // client and is never echoed.
    private static ReadResourceResult Read(Dictionary<string, (Resource Resource, string Text)> resources, string? uri) =>
        uri is not null && resources.TryGetValue(uri, out var found)
            ? new ReadResourceResult { Contents = [new TextResourceContents { Uri = found.Resource.Uri, MimeType = Markdown, Text = found.Text }] }
            : throw new McpProtocolException(UnknownResourceMessage, McpErrorCode.ResourceNotFound);

    private static async ValueTask<CallToolResult> CallAsync(
        WorkspaceReader reader, Dictionary<string, ToolCall> calls, CallToolRequestParams? request, CancellationToken cancellationToken)
    {
        // The MCP spec makes an unknown tool a protocol error (invalid params), not a tool result. The message is fixed:
        // the name came from the client and is never echoed.
        if (request?.Name is not { } name || !calls.TryGetValue(name, out var call))
        {
            throw new McpProtocolException(UnknownToolMessage, McpErrorCode.InvalidParams);
        }

        try
        {
            return await call(reader, request.Arguments, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ToolResults.Failure(ToolResults.From(ex));
        }
    }
}
