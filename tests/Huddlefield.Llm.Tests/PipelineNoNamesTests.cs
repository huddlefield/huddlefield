using Huddlefield.Core;
using Huddlefield.Ingest;
using Huddlefield.Privacy;
using Microsoft.Extensions.AI;

namespace Huddlefield.Llm.Tests;

/// <summary>
/// Rule 2 end to end: the real path from a transcript to the model request (adapter, redactor, pipeline, lens loader,
/// LensRunner), with a fake chat client in place of the API.
/// </summary>
public class PipelineNoNamesTests
{
    [Fact]
    public async Task OffsiteSample_NoNameOrMapEntryReachesTheRequest()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "samples", "offsite-compliance.vtt");
        var session = await VttAdapter.ReadAsync(path, TestContext.Current.CancellationToken);
        var lens = LensLoader.Load(LensFixture.Models, Path.Combine(AppContext.BaseDirectory, "lenses", "action-modes"));
        var recorded = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "lenses", "action-modes", "fixtures", "01-offsite-compliance.recorded.json"));
        var client = new FakeChatClient().Reply(recorded);
        var pipeline = new AnalysisPipeline(new PrivacyRedactor(), () => new LensRunner(client));

        var result = await pipeline.AnalyzeAsync(session, [lens], TestConsent.Everyone(session), TestContext.Current.CancellationToken);

        Assert.Equal(LensStatus.Completed, Assert.Single(result.Lenses).Status);
        var (messages, options) = Assert.Single(client.Calls);
        var sent = string.Join("\n", messages.Select(m => m.Text)) + "\n" + (options?.ResponseFormat as ChatResponseFormatJson)?.Schema;
        var names = session.Participants
            .SelectMany(p => p.DisplayLabel.Split(' ', StringSplitOptions.RemoveEmptyEntries).Append(p.DisplayLabel))
            .Distinct(StringComparer.Ordinal);
        Assert.All(names, name => Assert.DoesNotContain(name, sent, StringComparison.OrdinalIgnoreCase));
        Assert.All(session.Participants, p => Assert.DoesNotContain(p.Id, sent, StringComparison.Ordinal));
    }
}
