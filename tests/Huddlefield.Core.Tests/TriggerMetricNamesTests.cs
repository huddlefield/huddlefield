namespace Huddlefield.Core.Tests;

/// <summary>
/// Every trigger metric has a playbook name (M6 close): a missing arm would otherwise surface only as a
/// TypeInitializationException in PlaybookLoader, inside <c>analyze</c> after the paid lens calls or at <c>mcp</c> start.
/// </summary>
public sealed class TriggerMetricNamesTests
{
    [Fact]
    public void EveryMetric_HasItsOwnName()
    {
        var names = Enum.GetValues<TriggerMetric>().Select(TriggerMetricNames.Of).ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
    }
}
