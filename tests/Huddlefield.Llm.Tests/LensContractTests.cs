using Huddlefield.Core;
using Huddlefield.Privacy;

namespace Huddlefield.Llm.Tests;

/// <summary>
/// Runs every fixture of every lens under <c>lenses/</c> through the real path (load → redact → LensRunner →
/// pipeline checks), replaying the recorded model answer instead of calling the API.
/// </summary>
public class LensContractTests
{
    public static TheoryData<string, string> Fixtures() => LensFixture.All();

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task RecordedResponse_PassesTheContractAndMatchesExpectedLabels(string lensId, string fixture)
    {
        var f = LensFixture.Load(lensId, fixture);
        Assert.True(f.Recorded is not null, $"{lensId}/{fixture} has no recorded.json yet: record it with the live test.");
        var pipeline = new AnalysisPipeline(new PrivacyRedactor(), () => new LensRunner(new FakeChatClient().Reply(f.Recorded)));

        var result = await pipeline.AnalyzeAsync(f.Session, [f.Lens], TestConsent.Everyone(f.Session), TestContext.Current.CancellationToken);

        Assert.True(result.IsValid, string.Join("; ", result.Problems));
        var lensResult = Assert.Single(result.Lenses);
        Assert.Equal(1, lensResult.Attempts);
        var mismatches = f.CheckContract(lensResult);
        var agreement = f.Agreement(mismatches);
        Assert.True(
            agreement >= f.Expected.MinAgreement,
            $"Agreement {agreement:P0} is below {f.Expected.MinAgreement:P0}: {string.Join("; ", mismatches)}");
        if (f.Expected.Patterns is { } patterns)
        {
            Assert.Equal(
                patterns.Select(p => $"{p.Detector}: {string.Join(" ", p.Utterances)}"),
                lensResult.Patterns.Select(p => $"{p.Detector}: {string.Join(" ", p.Utterances)}"));
        }
    }

    [Theory]
    [InlineData("UF", "UF", "")]
    [InlineData("UF", "UPF", "PN")]
    [InlineData("DPF", "AVE", "UD PN FB")]
    [InlineData("NB", "DNB", "UD")]
    [InlineData("P", "no code", "UD PN FB")]
    public void DimensionScoring_CountsOnlyTheDimensionsThatDiffer(string expected, string got, string differing) =>
        Assert.Equal(differing, string.Join(' ', LensFixture.DimensionMismatches(expected, got)));

    [Theory]
    [InlineData(12, 1, "dimensions", 35.0 / 36)]
    [InlineData(10, 1, null, 0.9)]
    public void Agreement_IsOverLabelsOrOverLabelDimensions(int labels, int mismatches, string? scoring, double expected) =>
        Assert.Equal(expected, LensFixture.Agreement(labels, mismatches, scoring), 6);

    [Theory]
    [InlineData(FindingShape.Acts, "builds_on")]
    [InlineData(FindingShape.Replies, "builds_on → u0004")]
    public void ReplyLabels_IncludeTheTarget(FindingShape shape, string label) =>
        Assert.Equal(label, LensFixture.Label(new LensFinding("builds_on", ["P2", "P1"], ["u0006", "u0004"], "r", FindingConfidence.High), shape));

    [Fact]
    public void UnknownScoring_Fails() =>
        Assert.Throws<InvalidDataException>(() => LensFixture.Agreement(12, 0, "dimension"));

    [Fact]
    public void EveryLensFolder_Loads()
    {
        var folders = LensFixture.LensFolders().ToList();

        Assert.NotEmpty(folders);
        Assert.All(folders, folder => LensLoader.Load(LensFixture.Models, folder));
    }
}
