namespace Huddlefield.Core;

/// <summary>How a lens run ended.</summary>
public enum LensStatus
{
    /// <summary>Valid findings (possibly none).</summary>
    Completed,

    /// <summary>No valid answer after the retry, or the model declined (rule 3).</summary>
    Inconclusive,

    /// <summary>The session does not meet the lens requirements; no model call was made.</summary>
    Skipped,

    /// <summary>The API call failed after the SDK's retries (overloaded, rate limited, unreachable or rejected); there
    /// is no answer to judge, so nothing is stored for the lens and an earlier stored result stays.</summary>
    Failed,
}
