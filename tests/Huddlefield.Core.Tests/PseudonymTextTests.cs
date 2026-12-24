namespace Huddlefield.Core.Tests;

public sealed class PseudonymTextTests
{
    [Theory]
    [InlineData("P1 and P12 agreed.", new[] { "P1", "P12" })]
    [InlineData("_P5_ stayed quiet.", new[] { "P5" })] // Markdown italics in a model's text (M5 close)
    [InlineData("P1_x, (P2), P3.", new[] { "P1", "P2", "P3" })]
    [InlineData("MP1, P1x, XP12 and Pa.", new string[0])]
    public void FindsWholePseudonymsOnly(string text, string[] expected)
    {
        Assert.Equal(expected, PseudonymText.In(text));
    }
}
