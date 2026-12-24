namespace Huddlefield.Mcp.Tests;

/// <summary>
/// Ties between people labelled anon-n (M6 close): the order holds within a meeting but not across meetings, so two
/// tied people aren't always anon-1 and anon-2 in the same order.
/// </summary>
public sealed class AnonymousOrderTests
{
    private static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = Guid.Parse("00000000-0000-0000-0000-00000000000b");

    [Fact]
    public void SameMeeting_SameKey() =>
        Assert.Equal(AnonymousOrder.Key(Meeting(1), A), AnonymousOrder.Key(Meeting(1), A));

    [Fact]
    public void TiedPeople_AreNotInTheSameOrderInEveryMeeting()
    {
        // Fixed ids, so this is deterministic: over eight meetings A comes first in some and B in others.
        var aFirst = Enumerable.Range(1, 8)
            .Select(m => string.CompareOrdinal(AnonymousOrder.Key(Meeting(m), A), AnonymousOrder.Key(Meeting(m), B)) < 0)
            .ToList();

        Assert.Contains(true, aFirst);
        Assert.Contains(false, aFirst);
    }

    private static Guid Meeting(int n) => Guid.Parse($"10000000-0000-0000-0000-{n:D12}");
}
