namespace Huddlefield.Core.Tests;

public class FindingWordingTests
{
    [Theory]
    [InlineData("P1 is an introvert.", "introvert")]
    [InlineData("A NARCISSISTIC move.", "narcissistic")]
    [InlineData("Typical INTJ behaviour.", "INTJ")]
    [InlineData("Shows signs of depression.", "depression")]
    [InlineData("P3 is passive-aggressive.", "passive-aggressive")]
    [InlineData("Looks like ADHD.", "ADHD")]
    [InlineData("P1 is toxic in meetings.", "toxic")]
    public void PersonalityOrDiagnosisWords_AreFound(string text, string expected)
    {
        Assert.Equal(expected, FindingWording.FirstDisallowed(text), StringComparer.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("P2 challenges the Friday date by pointing to failing tests.")]
    [InlineData("P1 interrupts P3 and moves the topic on.")]
    [InlineData("Names the pattern of quick agreement with no concerns raised.")]
    [InlineData("Terms inside other words are not matched: untoxicated, adhdx, OCDs.")]
    [InlineData("A borderline interruption that depressed the energy of an insecure claim.")]
    public void BehaviourDescriptions_PassUnflagged(string text)
    {
        Assert.Null(FindingWording.FirstDisallowed(text));
    }
}
