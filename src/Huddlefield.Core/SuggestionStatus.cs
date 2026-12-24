namespace Huddlefield.Core;

/// <summary>Where a stored suggestion's success check stands (migration 0007's <c>status</c>; ADR 0012).</summary>
public enum SuggestionStatus
{
    /// <summary>No later stored session can be checked yet.</summary>
    Open,

    /// <summary>The first checkable later session met the target.</summary>
    Improved,

    /// <summary>It missed the target but was no further the wrong way than the suggestion's own session.</summary>
    Unchanged,

    /// <summary>It was strictly further the wrong way than the suggestion's own session.</summary>
    Worse,

    /// <summary>Ended without a result: the entry or the lens changed, so no like-for-like check is possible.</summary>
    Closed,
}
