using Huddlefield.Core;
using Huddlefield.Privacy;

namespace Huddlefield.Llm.Tests;

/// <summary>
/// Calls Claude for real on every lens fixture. Skipped unless <c>HUDDLEFIELD_LIVE_TESTS=1</c>, so
/// <c>dotnet test</c> and CI never spend money. Run after prompt, schema or SDK changes and before a release:
/// <c>HUDDLEFIELD_LIVE_TESTS=1 dotnet test --filter live=true</c>. Add <c>HUDDLEFIELD_RECORD_FIXTURES=1</c> to
/// write each raw answer to the fixture's recorded.json in the source tree.
/// </summary>
/// <remarks>
/// Only the redacted, pseudonymized fixture reaches the model (rule 2). Agreement with the expected labels is
/// reported, not asserted: a live model may differ, and a human decides whether the label or the prompt is wrong.
/// Recording writes to the source tree; the copy in the test output stays stale until the next build.
/// </remarks>
public class LensLiveTests
{
    private const string LiveVariable = "HUDDLEFIELD_LIVE_TESTS";
    private const string RecordVariable = "HUDDLEFIELD_RECORD_FIXTURES";

    // Sonnet 5.5 list prices in US dollars per million tokens, for the printed estimate only.
    private const double InputPrice = 2.00;
    private const double OutputPrice = 10.00;
    private const double CacheReadPrice = 0.20;
    private const double CacheWritePrice = 2.50;

    // Sonnet 5.5 does not cache prompts shorter than this.
    private const int MinimumCacheableTokens = 512;

    public static TheoryData<string, string> Fixtures() => LensFixture.All();

    [Theory]
    [Trait("live", "true")]
    [MemberData(nameof(Fixtures))]
    public async Task LiveModel_PassesTheContract(string lensId, string fixture)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable(LiveVariable) == "1", $"Live API test: set {LiveVariable}=1 to run.");

        var f = LensFixture.Load(lensId, fixture);
        using var client = new CapturingChatClient(ChatClientFactory.Create());
        var pipeline = new AnalysisPipeline(new PrivacyRedactor(), () => new LensRunner(client));

        var result = await pipeline.AnalyzeAsync(f.Session, [f.Lens], TestConsent.Everyone(f.Session), TestContext.Current.CancellationToken);

        Assert.True(result.IsValid, string.Join("; ", result.Problems));
        var lensResult = Assert.Single(result.Lenses);
        Assert.True(lensResult.Status == LensStatus.Completed, lensResult.Reason);
        var mismatches = f.CheckContract(lensResult);
        var output = TestContext.Current.TestOutputHelper;
        output?.WriteLine($"{lensId}/{fixture}: {client.Calls} call(s), agreement {f.Agreement(mismatches):P0}");
        output?.WriteLine("  " + Describe(lensResult.Usage));
        foreach (var mismatch in mismatches)
        {
            output?.WriteLine("  " + mismatch);
        }

        if (Environment.GetEnvironmentVariable(RecordVariable) == "1")
        {
            Assert.NotNull(client.LastText);
            var path = Path.GetFullPath(f.SourceRecordedPath());
            await File.WriteAllTextAsync(path, client.LastText.Trim() + "\n", TestContext.Current.CancellationToken);
            output?.WriteLine($"Recorded to {path}");
        }
    }

    [Fact]
    [Trait("live", "true")]
    public async Task LiveModel_SecondCallReadsThePromptCache()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable(LiveVariable) == "1", $"Live API test: set {LiveVariable}=1 to run.");

        // Two identical lens calls back to back: the first writes the system prompt to the cache, the second reads it.
        var (lensId, fixture) = LensFixture.All().First().Data;
        var f = LensFixture.Load(lensId, fixture);
        using var client = ChatClientFactory.Create();
        var pipeline = new AnalysisPipeline(new PrivacyRedactor(), () => new LensRunner(client));
        var output = TestContext.Current.TestOutputHelper;

        var first = Assert.Single((await pipeline.AnalyzeAsync(f.Session, [f.Lens], TestConsent.Everyone(f.Session), TestContext.Current.CancellationToken)).Lenses);
        var second = Assert.Single((await pipeline.AnalyzeAsync(f.Session, [f.Lens], TestConsent.Everyone(f.Session), TestContext.Current.CancellationToken)).Lenses);

        output?.WriteLine($"{lensId}/{fixture}, model {f.Lens.Model}, effort {f.Lens.Effort}");
        output?.WriteLine("  call 1: " + Describe(first.Usage));
        output?.WriteLine("  call 2: " + Describe(second.Usage));
        Assert.True(first.Usage is not null && second.Usage is not null, "The client reported no usage.");
        Assert.True(
            second.Usage.CacheReadTokens >= MinimumCacheableTokens,
            $"Call 2 read {second.Usage.CacheReadTokens} tokens from the cache. Check, in order: the prompt length "
            + $"(minimum {MinimumCacheableTokens} tokens), anything in the prompt that changes between calls, and the model or effort.");
    }

    private static string Describe(LensUsage? usage)
    {
        if (usage is null)
        {
            return "usage: not reported";
        }

        var uncached = usage.InputTokens - usage.CacheReadTokens - usage.CacheWriteTokens;
        var cost = ((uncached * InputPrice) + (usage.CacheReadTokens * CacheReadPrice)
            + (usage.CacheWriteTokens * CacheWritePrice) + (usage.OutputTokens * OutputPrice)) / 1_000_000;
        return $"input {usage.InputTokens} (cache read {usage.CacheReadTokens}, cache write {usage.CacheWriteTokens}), "
            + $"output {usage.OutputTokens}, estimated ${cost:0.0000}";
    }
}
