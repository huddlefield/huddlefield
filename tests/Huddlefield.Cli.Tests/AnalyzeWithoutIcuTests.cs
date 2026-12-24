using System.Globalization;
using Huddlefield.Core;

namespace Huddlefield.Cli.Tests;

// Runs for real only without ICU: CI runs this class with DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1, as on a Linux
// without libicu. With ICU it is skipped; every other analyze test covers that case.
public class AnalyzeWithoutIcuTests
{
    private static readonly string Sample = Path.Combine(AppContext.BaseDirectory, "samples", "team-sync.vtt");

    private static bool HasIcu()
    {
        try
        {
            _ = CultureInfo.GetCultureInfo("fr-FR");
            return true;
        }
        catch (CultureNotFoundException)
        {
            return false;
        }
    }

    [Fact]
    public async Task Analyze_RefusesBeforeReadingOrStoringAnything()
    {
        Assert.SkipWhen(HasIcu(), "This system has ICU; CI runs this test without it.");
        using var temp = new TempFolder();
        using var output = new StringWriter();
        using var error = new StringWriter();
        var request = new AnalyzeRequest(new FileInfo(Sample), "demo", ["action-modes"], AppContext.BaseDirectory, temp.DatabasePath);

        var exit = await AnalyzeCommand.RunAsync(request, output, error,
            () => throw new InvalidOperationException("No lens may run without ICU."), TestContext.Current.CancellationToken);

        Assert.Equal(1, exit);
        Assert.Equal(AnalyzeCommand.NoAccentFoldingMessage + Environment.NewLine, error.ToString());
        Assert.Empty(output.ToString());
        Assert.False(File.Exists(temp.DatabasePath));
        Assert.False(AccentFolding.IsAvailable);
    }
}
