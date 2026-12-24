namespace Huddlefield.Mcp;

/// <summary>
/// What a failed call returns (ADR 0013). <paramref name="Message"/> is always one of this project's fixed texts:
/// never an argument, a path, a name or exception text.
/// </summary>
/// <param name="Category">One of <see cref="ToolCategory"/>.</param>
/// <param name="Retryable">Whether the same call may succeed later without anyone changing anything.</param>
/// <param name="Message">What went wrong and who can fix it.</param>
internal sealed record ToolError(string Category, bool Retryable, string Message);
