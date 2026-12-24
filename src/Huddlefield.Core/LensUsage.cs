namespace Huddlefield.Core;

/// <summary>
/// Tokens one lens run used, summed over every attempt (a retry included).
/// </summary>
/// <param name="InputTokens">All input tokens, including those read from or written to the prompt cache.</param>
/// <param name="CacheReadTokens">Input tokens served from the prompt cache (billed at a fraction of the input price).</param>
/// <param name="CacheWriteTokens">Input tokens written to the prompt cache (billed slightly above the input price).</param>
/// <param name="OutputTokens">Output tokens, including any thinking.</param>
public sealed record LensUsage(long InputTokens, long CacheReadTokens, long CacheWriteTokens, long OutputTokens)
{
    public LensUsage Add(LensUsage other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new(
            InputTokens + other.InputTokens,
            CacheReadTokens + other.CacheReadTokens,
            CacheWriteTokens + other.CacheWriteTokens,
            OutputTokens + other.OutputTokens);
    }
}
