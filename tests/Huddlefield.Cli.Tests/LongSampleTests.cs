using Huddlefield.Core;

namespace Huddlefield.Cli.Tests;

/// <summary>
/// M8 Step 5: <c>samples/team-planning-long.vtt</c> (323 utterances) through <c>analyze</c>, so each lens's
/// <c>chunking</c> settings split a real sample. The fake runner answers every chunk; no model is called.
/// </summary>
public sealed class LongSampleTests : IDisposable
{
    private static readonly string Output = AppContext.BaseDirectory;
    private static readonly string Sample = Path.Combine(Output, "samples", "team-planning-long.vtt");

    private readonly TempFolder temp = new();

    private sealed class RecordingRunner : ILensRunner
    {
        public List<RedactedSession> Chunks { get; } = [];

        public Task<LensResult> RunAsync(LensDefinition lens, RedactedSession session, CancellationToken cancellationToken)
        {
            lock (Chunks)
            {
                Chunks.Add(session);
            }

            return Task.FromResult(new LensResult(lens.Id, LensStatus.Completed, [], 0, 1, null));
        }
    }

    [Theory]
    [InlineData("action-modes")]
    [InlineData("interaction-field")]
    [InlineData("reply-relations")]
    public async Task EachLens_CodesTheLongSampleInThreeChunks(string lensId)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await ConsentedStore.CreateAsync(temp.DatabasePath, "demo", ["Dana Lee", "Sam Ortiz", "Kai Moreno", "Priya Nair"], cancellationToken, "group,role_profile,pairs");
        var runner = new RecordingRunner();
        using var output = new StringWriter();
        using var error = new StringWriter();
        var request = new AnalyzeRequest(new FileInfo(Sample), "demo", [lensId], Path.Combine(Output, "lenses"), temp.DatabasePath);

        var exit = await AnalyzeCommand.RunAsync(request, output, error, () => runner, cancellationToken);

        Assert.True(exit == 0, error.ToString());
        Assert.True(runner.Chunks.Count > 0, output.ToString());
        Assert.Equal(new[] { 29, 150, 156 }, runner.Chunks.Select(c => c.Utterances.Count).Order());
        Assert.Equal(new[] { 0, 6, 6 }, runner.Chunks.Select(c => c.ContextUtterances).Order());
        Assert.Equal(323, runner.Chunks.Sum(c => c.CodedUtterances.Count()));
        Assert.Contains("# Conversation report: demo", output.ToString(), StringComparison.Ordinal);
    }

    public void Dispose() => temp.Dispose();
}
