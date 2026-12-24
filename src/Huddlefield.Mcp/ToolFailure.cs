namespace Huddlefield.Mcp;

/// <summary>
/// A tool stops with a <see cref="ToolError"/> it chose; <see cref="ToolResults.From"/> returns it as is. The
/// message-only constructors exist for the exception pattern and always report the fixed internal error, so text
/// passed to them never reaches a client.
/// </summary>
internal sealed class ToolFailure : Exception
{
    private static readonly ToolError InternalError = new(ToolCategory.Internal, false, ToolResults.InternalMessage);

    public ToolFailure()
        : this(InternalError)
    {
    }

    public ToolFailure(string message)
        : base(message) => Error = InternalError;

    public ToolFailure(string message, Exception innerException)
        : base(message, innerException) => Error = InternalError;

    public ToolFailure(ToolError error)
        : base(error.Message) => Error = error;

    public ToolError Error { get; }

    public static ToolFailure InvalidInput(string message) => new(new ToolError(ToolCategory.InvalidInput, false, message));
}
