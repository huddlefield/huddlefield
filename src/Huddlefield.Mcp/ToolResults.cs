using System.Data.Common;
using System.Text.Json;
using System.Text.Json.Nodes;
using Huddlefield.Store;
using ModelContextProtocol.Protocol;

namespace Huddlefield.Mcp;

/// <summary>
/// Turns a tool's answer or failure into a <see cref="CallToolResult"/>: the same JSON as structured content and as
/// text. Exceptions become fixed messages (ADR 0013); their text never reaches the client.
/// </summary>
internal static class ToolResults
{
    public const string InternalMessage =
        "Something went wrong in the Huddlefield server. The coach can check the store with the huddlefield CLI.";

    public const string WorkspaceGoneMessage =
        "The team this server was started for is no longer in the store. The coach can restart the server with another --team.";

    public static CallToolResult Success(JsonObject payload) => Result(payload, isError: false);

    public static CallToolResult Failure(ToolError error) => Result(
        new JsonObject
        {
            ["category"] = error.Category,
            ["retryable"] = error.Retryable,
            ["message"] = error.Message,
        },
        isError: true);

    /// <summary>The error for <paramref name="exception"/>; never its message unless it is one of ours.</summary>
    public static ToolError From(Exception exception) => exception switch
    {
        ToolFailure failure => failure.Error,
        StoreUnavailableException store => new ToolError(ToolCategory.Unavailable, false, store.Reason switch
        {
            StoreUnavailableReason.Missing => "The Huddlefield store isn't there. The coach can check the --db path the server was started with.",
            StoreUnavailableReason.OlderSchema => "The store was made by an older Huddlefield. The coach can upgrade it by running any huddlefield command on it once.",
            StoreUnavailableReason.NewerSchema => "The store was made by a newer Huddlefield. The coach needs to update Huddlefield.",
            _ => InternalMessage,
        }),
        DbException when StoreErrors.IsBusy(exception) => new ToolError(ToolCategory.Unavailable, true,
            "The store is busy, most likely with a huddlefield command writing to it. Try again in a few seconds."),
        DbException => new ToolError(ToolCategory.Unavailable, false,
            "The store can't be read. The coach can check it with the huddlefield CLI."),
        IOException => new ToolError(ToolCategory.Unavailable, true, "The store file can't be opened right now. Try again in a few seconds."),
        UnauthorizedAccessException => new ToolError(ToolCategory.Unavailable, false,
            "The server may not read the store file. The coach can check its permissions."),
        _ => new ToolError(ToolCategory.Internal, false, InternalMessage),
    };

    private static CallToolResult Result(JsonObject payload, bool isError) => new()
    {
        IsError = isError,
        StructuredContent = JsonSerializer.SerializeToElement(payload),
        Content = [new TextContentBlock { Text = payload.ToJsonString() }],
    };
}
