namespace Huddlefield.Evals.Tests;

public sealed class ProgramTests
{
    private static readonly Repo Repo = Repo.Load();

    [Fact]
    public void A_limit_takes_cases_round_robin_across_entries()
    {
        var picked = Program.Pick(Repo.Cases, Program.Options(["--limit", "5"]));
        Assert.Equal(["ls-01", "si-01", "cc-01", "ls-02", "si-02"], picked.Select(c => c.Case.Id));
    }

    [Fact]
    public void Cases_are_picked_by_id()
    {
        Assert.Equal(["si-05"], Program.Pick(Repo.Cases, Program.Options(["--cases", "si-05"])).Select(c => c.Case.Id));
        Assert.Throws<ArgumentException>(() => Program.Pick(Repo.Cases, Program.Options(["--cases", "zz-99"])));
    }

    [Theory]
    [InlineData("--limit", "2", "--cases", "cc-01")]
    [InlineData("--reps")]
    [InlineData("reps", "3")]
    [InlineData("--rep", "3")]
    public void Bad_options_are_refused(params string[] args)
    {
        Assert.Throws<ArgumentException>(() => Program.Options(args));
    }

    [Theory]
    [InlineData("null", "--reps", "3")]
    [InlineData("judge-check", "--model", "sonnet")]
    [InlineData("gate-check", "--force")]
    [InlineData("gate", "--reps", "1")]
    [InlineData("gate", "--lens-tests", "skipped")]
    public async Task Commands_without_options_refuse_them(params string[] args)
    {
        // Refused before any work: judge-check would otherwise make paid calls with the flag ignored.
        Assert.NotEqual(0, await Program.RunAsync(args, TestContext.Current.CancellationToken));
    }
}
