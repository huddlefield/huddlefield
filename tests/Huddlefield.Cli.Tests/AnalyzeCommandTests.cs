using System.Text.Json;
using Huddlefield.Core;
using Huddlefield.Reports;

namespace Huddlefield.Cli.Tests;

public class AnalyzeCommandTests(SampleStoreFixture store) : IClassFixture<SampleStoreFixture>
{
    private static readonly string Output = AppContext.BaseDirectory;
    private static readonly string LensesRoot = Path.Combine(Output, "lenses");
    private static readonly string Sample = Path.Combine(Output, "samples", "team-sync.vtt");
    private static readonly string Offsite = Path.Combine(Output, "samples", "offsite-compliance.vtt");

    private sealed class FakeLensRunner(Func<LensDefinition, LensResult> answer) : ILensRunner
    {
        public int Runs { get; private set; }

        public Task<LensResult> RunAsync(LensDefinition lens, RedactedSession session, CancellationToken cancellationToken)
        {
            Runs++;
            return Task.FromResult(answer(lens));
        }
    }

    private sealed record Run(int ExitCode, string Output, string Error, int RunnersCreated);

    // Every speaker in the samples has group and role_profile consent in the shared store (AnalyzeIdentityTests and
    // AnalyzeConsentTests cover missing people and consent).
    private async Task<Run> AnalyzeAsync(
        string file, string[] lenses, Func<ILensRunner>? createRunner = null, string? lensesRoot = null, string? model = null)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var created = 0;
        createRunner ??= () => throw new InvalidOperationException("No runner expected in this test.");
        var request = new AnalyzeRequest(new FileInfo(file), "demo", lenses, lensesRoot ?? LensesRoot, store.DatabasePath, Model: model);

        var exit = await AnalyzeCommand.RunAsync(request, output, error, () =>
        {
            created++;
            return createRunner();
        }, TestContext.Current.CancellationToken);

        return new Run(exit, output.ToString(), error.ToString(), created);
    }

    // The recorded live action-modes answer for the offsite fixture, as the LensRunner would return it.
    internal static LensResult RecordedActionModes(LensDefinition lens)
    {
        var recorded = File.ReadAllText(Path.Combine(LensesRoot, "action-modes", "fixtures", "01-offsite-compliance.recorded.json"));
        using var document = JsonDocument.Parse(recorded);
        List<LensFinding> findings =
        [
            .. document.RootElement.GetProperty("findings").EnumerateArray().Select(f => new LensFinding(
                f.GetProperty("code").GetString()!,
                [.. f.GetProperty("participants").EnumerateArray().Select(p => p.GetString()!)],
                [.. f.GetProperty("evidence").EnumerateArray().Select(e => e.GetString()!)],
                f.GetProperty("rationale").GetString()!,
                Enum.Parse<FindingConfidence>(f.GetProperty("confidence").GetString()!, ignoreCase: true))),
        ];
        return new LensResult(lens.Id, LensStatus.Completed, findings, 0, 1, null, new LensUsage(2680, 2317, 0, 641));
    }

    [Fact]
    public async Task PlainAnalyze_IsTheM1ReportPlusTheConsentBasis()
    {
        var run = await AnalyzeAsync(Sample, []);

        Assert.Equal(0, run.ExitCode);
        Assert.StartsWith("Stored session ", run.Error, StringComparison.Ordinal);
        Assert.Equal(
            File.ReadAllText(Path.Combine(Output, "m1-report.verified.md")).TrimStart('﻿')
            + "\n---\n\n" + MarkdownReport.IntendedUse + "\n\nConsent: checked per person before analysis.\n"
            + "- Dana Lee: verbal (weaker evidence), given 2026-10-20 (group, role_profile)\n"
            + "- Sam Ortiz: verbal (weaker evidence), given 2026-10-20 (group, role_profile)\n"
            + "- Priya Nair: verbal (weaker evidence), given 2026-10-20 (group, role_profile)\n",
            run.Output);
        Assert.Equal(0, run.RunnersCreated);
    }

    [Fact]
    public async Task UnknownLens_FailsAndListsTheAvailableOnes()
    {
        var run = await AnalyzeAsync(Sample, ["nosuchlens"]);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("Unknown lens 'nosuchlens'. Available: action-modes, interaction-field, reply-relations", run.Error, StringComparison.Ordinal);
        Assert.Equal(0, run.RunnersCreated);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../action-modes")]
    [InlineData("action-modes/fixtures")]
    public async Task LensIdThatIsNotAFolderName_IsRejected(string id)
    {
        var run = await AnalyzeAsync(Offsite, [id]);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains($"Invalid lens id '{id}'", run.Error, StringComparison.Ordinal);
        Assert.Equal(0, run.RunnersCreated);
    }

    [Fact]
    public async Task RepeatedLens_RunsOnce()
    {
        var runner = new FakeLensRunner(RecordedActionModes);

        var run = await AnalyzeAsync(Offsite, ["action-modes", "action-modes"], () => runner);

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(1, runner.Runs);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(run.Output, "## Lens: "));
    }

    [Fact]
    public async Task BrokenLensFolder_FailsBeforeAnyCall()
    {
        var root = Path.Combine(Path.GetTempPath(), "huddlefield-cli-lenses-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "broken"));
        File.Copy(Path.Combine(LensesRoot, "models.json"), Path.Combine(root, "models.json"));
        try
        {
            var run = await AnalyzeAsync(Offsite, ["broken"], lensesRoot: root);

            Assert.Equal(1, run.ExitCode);
            Assert.Contains("missing lens.json", run.Error, StringComparison.Ordinal);
            Assert.Equal(0, run.RunnersCreated);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(null, "claude-sonnet-5-5")]
    [InlineData("opus", "claude-opus-5-5")]
    [InlineData("Haiku", "claude-haiku-5-5")]
    public async Task Model_IsTheLensTierUnlessChosen(string? model, string id)
    {
        string? asked = null;
        var runner = new FakeLensRunner(lens =>
        {
            asked = lens.Model;
            return RecordedActionModes(lens);
        });

        var run = await AnalyzeAsync(Offsite, ["action-modes"], () => runner, model: model);

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(id, asked);
    }

    [Fact]
    public async Task UnknownModel_FailsBeforeAnyCallAndListsTheCatalog()
    {
        var run = await AnalyzeAsync(Offsite, ["action-modes"], model: "gpt-5");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("Unknown model 'gpt-5'. Available: haiku, sonnet, opus", run.Error, StringComparison.Ordinal);
        Assert.Equal(0, run.RunnersCreated);
    }

    [Fact]
    public async Task ModelWithoutALens_Fails()
    {
        var run = await AnalyzeAsync(Offsite, [], model: "opus");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("add --lens", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnrelatedPipelineError_IsNotReportedAsAMissingKey()
    {
        var runner = new FakeLensRunner(_ => throw new InvalidOperationException("A bug inside the runner."));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => AnalyzeAsync(Offsite, ["action-modes"], () => runner));

        Assert.Equal("A bug inside the runner.", ex.Message);
    }

    [Fact]
    public async Task SessionShorterThanTheLensMinimum_IsSkippedWithoutACall()
    {
        var run = await AnalyzeAsync(Sample, ["action-modes"]);

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("Skipped: The lens needs at least 120 s of conversation", run.Output, StringComparison.Ordinal);
        Assert.Equal(0, run.RunnersCreated);
    }

    [Fact]
    public async Task MissingApiKey_FailsWithTheVariableName()
    {
        var run = await AnalyzeAsync(Offsite, ["action-modes"],
            () => throw new InvalidOperationException("No API key: set the HUDDLEFIELD_ANTHROPIC_API_KEY user environment variable to an Anthropic API key."));

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("HUDDLEFIELD_ANTHROPIC_API_KEY", run.Error, StringComparison.Ordinal);
        Assert.Empty(run.Output);
    }

    [Fact]
    public async Task InconclusiveLens_IsReportedAndNoted()
    {
        var runner = new FakeLensRunner(lens => new LensResult(lens.Id, LensStatus.Inconclusive, [], 0, 2, "No valid answer after 2 attempts: $.findings: expected array"));

        var run = await AnalyzeAsync(Offsite, ["action-modes"], () => runner);

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("Inconclusive: No valid answer after 2 attempts", run.Output, StringComparison.Ordinal);
        Assert.Contains("action-modes was inconclusive", run.Error, StringComparison.Ordinal);
        Assert.Equal(1, runner.Runs);
    }

    [Theory]
    [InlineData(true, 2, "The API call failed with HTTP 529 (overloaded) after retrying.", "Run it again later.")]
    [InlineData(false, 1, "The API call failed with HTTP 401 (API key rejected: check HUDDLEFIELD_ANTHROPIC_API_KEY).", "Fix this and run it again.")]
    public async Task FailedLens_IsReportedNoted_AndExitsByWhetherARetryCanHelp(bool canRetry, int exitCode, string reason, string advice)
    {
        // The class shares one store, so an earlier test may have stored Offsite: whether "kept" follows depends on the
        // test order, and ResultStoreTests checks it instead.
        var runner = new FakeLensRunner(lens => new LensResult(lens.Id, LensStatus.Failed, [], 0, 1, reason, CanRetry: canRetry));

        var run = await AnalyzeAsync(Offsite, ["action-modes"], () => runner);

        Assert.Equal(exitCode, run.ExitCode);
        Assert.Contains($"Failed: {reason}", run.Output, StringComparison.Ordinal);
        Assert.Contains($"Note: action-modes failed: {reason} {advice}", run.Error, StringComparison.Ordinal);
    }

    // Answers with one point about the first person, citing the first id it may cite, or fails like an overloaded API.
    private sealed class FakeSynthesisRunner(bool fail = false) : ISynthesisRunner
    {
        public int Calls { get; private set; }

        public string? Model { get; private set; }

        public Task<SynthesisResult> RunAsync(SynthesisDefinition synthesis, SynthesisInput input, CancellationToken cancellationToken)
        {
            Calls++;
            Model = synthesis.Model;
            if (fail)
            {
                return Task.FromResult(new SynthesisResult(LensStatus.Failed, [], 0, 1, "The API call failed with HTTP 529 (overloaded) after retrying.",
                    null, synthesis.Model, null, synthesis.Version));
            }

            var who = input.People[0].Pseudonym;
            return Task.FromResult(new SynthesisResult(LensStatus.Completed,
                [new SynthesisObservation($"{who} opened the meeting.", [who], [input.CitableIds.Order(StringComparer.Ordinal).First()], null)],
                0, 1, null, null, synthesis.Model, null, synthesis.Version));
        }
    }

    private Task<(Run Run, FakeSynthesisRunner Summarizer)> AnalyzeWithSummaryAsync(params string[] lenses) =>
        AnalyzeWithSummaryAsync(new FakeSynthesisRunner(), null, lenses);

    private async Task<(Run Run, FakeSynthesisRunner Summarizer)> AnalyzeWithSummaryAsync(FakeSynthesisRunner summarizer, string? model, params string[] lenses)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var runner = new FakeLensRunner(lens => lens.Id == "action-modes" ? RecordedActionModes(lens) : new LensResult(lens.Id, LensStatus.Completed, [], 0, 1, null));
        var request = new AnalyzeRequest(new FileInfo(Offsite), "demo", lenses, LensesRoot, store.DatabasePath, Model: model,
            SynthesisFolder: Path.Combine(Output, "synthesis"));

        var exit = await AnalyzeCommand.RunAsync(request, output, error, () => runner, () => summarizer, TestContext.Current.CancellationToken);

        return (new Run(exit, output.ToString(), error.ToString(), 0), summarizer);
    }

    [Fact]
    public async Task TwoLenses_AddASummaryWithNames()
    {
        var (run, summarizer) = await AnalyzeWithSummaryAsync("action-modes", "interaction-field");

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(1, summarizer.Calls);
        var summary = run.Output[run.Output.IndexOf("## Summary", StringComparison.Ordinal)..run.Output.IndexOf("## Lens:", StringComparison.Ordinal)];
        Assert.Contains("opened the meeting.", summary, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\bP\d+\b", summary);
    }

    [Fact]
    public async Task FailedSummary_IsANote_AndLeavesTheExitCode()
    {
        // The summary is never stored, so its failure is no reason to retry the run: exit 0, with a note and the reason.
        var (run, _) = await AnalyzeWithSummaryAsync(new FakeSynthesisRunner(fail: true), null, "action-modes", "interaction-field");

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("Note: the summary is not available (failed): The API call failed with HTTP 529 (overloaded) after retrying.", run.Error, StringComparison.Ordinal);
        Assert.Contains("Summary not available (failed):", run.Output, StringComparison.Ordinal);
        Assert.Contains("## Lens: Action modes", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BrokenSynthesisFolder_IsANote_AndTheRunGoesOnWithoutASummary()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var summarizer = new FakeSynthesisRunner();
        var runner = new FakeLensRunner(lens => lens.Id == "action-modes" ? RecordedActionModes(lens) : new LensResult(lens.Id, LensStatus.Completed, [], 0, 1, null));
        var missing = Path.Combine(Path.GetTempPath(), "huddlefield-no-synthesis-" + Guid.NewGuid().ToString("N"));
        var request = new AnalyzeRequest(new FileInfo(Offsite), "demo", ["action-modes", "interaction-field"], LensesRoot, store.DatabasePath, SynthesisFolder: missing);

        var exit = await AnalyzeCommand.RunAsync(request, output, error, () => runner, () => summarizer, TestContext.Current.CancellationToken);

        Assert.Equal(0, exit);
        Assert.Equal(0, summarizer.Calls);
        Assert.Contains("Note: no summary this run: Synthesis", error.ToString(), StringComparison.Ordinal);
        Assert.Contains("folder not found", error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("## Summary", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ModelOption_AppliesToTheSummaryToo()
    {
        var (_, summarizer) = await AnalyzeWithSummaryAsync(new FakeSynthesisRunner(), "opus", "action-modes", "interaction-field");

        Assert.Equal("claude-opus-5-5", summarizer.Model);
    }

    [Fact]
    public async Task OneLens_MakesNoSummaryCall()
    {
        var (run, summarizer) = await AnalyzeWithSummaryAsync("action-modes");

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(0, summarizer.Calls);
        Assert.DoesNotContain("## Summary", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CompletedLens_AddsTheLensSectionUsageAndConsentNote()
    {
        var runner = new FakeLensRunner(RecordedActionModes);

        var run = await AnalyzeAsync(Offsite, ["action-modes"], () => runner);

        Assert.Equal(0, run.ExitCode);
        Assert.StartsWith("Stored session ", run.Error, StringComparison.Ordinal);
        await Verify(run.Output, extension: "md");
    }
}
