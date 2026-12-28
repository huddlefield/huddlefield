namespace Huddlefield.Core.Tests;

public class ConsentFormVersionTests
{
    [Theory]
    [InlineData("v4", 4, true)]
    [InlineData("v10", 4, true)]
    [InlineData("v3", 4, false)]
    [InlineData("v2", 2, true)]
    [InlineData(null, 2, false)]
    [InlineData("", 2, false)]
    [InlineData("v04", 4, false)]
    [InlineData("V4", 4, false)]
    [InlineData("v4.1", 4, false)]
    [InlineData("v99999999999", 4, false)]
    public void Covers_OnlyThatFormOrALaterOne(string? version, int first, bool expected) =>
        Assert.Equal(expected, ConsentFormVersion.Covers(version, first));
}
