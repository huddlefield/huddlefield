using System.Text.Json;
using Microsoft.Extensions.AI;

namespace Huddlefield.Cli.Tests;

/// <summary>The consent form <c>ask</c>'s own tools require, on a stored meeting (ADR 0020).</summary>
public sealed class SessionToolsTests : IDisposable
{
    private const string Team = "Alpha";
    private static readonly string LensesRoot = Path.Combine(AppContext.BaseDirectory, "lenses");
    private static readonly string Offsite = Path.Combine(AppContext.BaseDirectory, "samples", "offsite-compliance.vtt");
    private readonly TempFolder temp = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => temp.Dispose();

    [Theory]
    [InlineData("v3", false)]
    [InlineData("v4", true)]
    public async Task SessionMetrics_NeedEverySpeakerOnFormV4(string oneSpeakersForm, bool shown)
    {
        await ConsentedStore.CreateAsync(temp.DatabasePath, Team, ["Alex Rivera", "Bea Novak"], Token);
        await ConsentedStore.AddAsync(temp.DatabasePath, Team, "Chen Wu", Token, template: oneSpeakersForm);
        var request = new AnalyzeRequest(new FileInfo(Offsite), Team, [], LensesRoot, temp.DatabasePath, "2026-10-22");
        var analyzed = await PeopleCommandTests.RunAsync((o, e) => AnalyzeCommand.RunAsync(
            request, o, e, () => throw new InvalidOperationException("No lens was asked for."), Token));
        Assert.True(analyzed.ExitCode == 0, analyzed.Error);

        await using var session = await SessionTools.StartAsync(temp.DatabasePath, Team, [], Token);
        var list = await CallAsync(session, "list_sessions", []);
        var id = JsonDocument.Parse(list).RootElement.GetProperty("sessions")[0].GetProperty("id").GetString();
        var metrics = await CallAsync(session, "get_session_metrics", new() { ["session_id"] = id });

        Assert.Equal(shown, metrics.Contains("speaking_share", StringComparison.Ordinal));
        Assert.Equal(!shown, metrics.Contains("\"category\":\"consent\"", StringComparison.Ordinal));
    }

    private static async Task<string> CallAsync(SessionTools session, string tool, AIFunctionArguments arguments) =>
        (await session.Tools.Single(t => t.Name == tool).InvokeAsync(arguments, Token))!.ToString()!;
}
