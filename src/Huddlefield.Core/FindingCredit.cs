namespace Huddlefield.Core;

/// <summary>
/// Who a finding counts for. An act names whoever took part in it, and each of them is credited; a reply names the
/// replier first and the person replied to second, and only the replier is credited: the other did nothing in it.
/// </summary>
public static class FindingCredit
{
    /// <summary>The findings as they count per person: for replies, each names only its replier.</summary>
    public static IReadOnlyList<LensFinding> Of(FindingShape shape, IReadOnlyList<LensFinding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        return shape == FindingShape.Replies ? [.. findings.Select(f => f with { Participants = [.. f.Participants.Take(1)] })] : findings;
    }
}
