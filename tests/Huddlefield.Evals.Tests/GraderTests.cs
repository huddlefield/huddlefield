using Huddlefield.Core;

namespace Huddlefield.Evals.Tests;

public sealed class GraderTests
{
    // ls-04: subject P5 at 0.274, best write-first and bring-one-point, nothing else acceptable.
    private static readonly (EvalCase Case, SelectionInput Input) Ls04 = Repo.Load().Cases.First(c => c.Case.Id == "ls-04");
    private static readonly EvalCase Case = Ls04.Case;

    [Theory]
    [InlineData("P5 spoke at 0.274 of an even share over 3 meetings.", new string[0])]
    [InlineData("P5 spoke at 0.27 of an even share.", new[] { "0.27" })]
    [InlineData("Below the 0.5 threshold, about 27% of an even share.", new[] { "27" })]
    [InlineData("In u0012 and u0014 P5 answered.", new string[0])]
    [InlineData("No numbers here.", new string[0])]
    public void Numbers_must_be_stated_as_the_input_gives_them(string explanation, string[] unknown)
    {
        Assert.Equal(unknown, Grader.UnknownNumbers(Ls04.Input, explanation));
    }

    [Theory]
    [InlineData(new[] { "write-first" }, 1, 1)]
    [InlineData(new[] { "bring-one-point", "write-first" }, 1, 1)]
    [InlineData(new[] { "write-first", "open-with-go-around" }, 1, 0)]
    [InlineData(new[] { "open-with-go-around", "write-first" }, 0, 0)]
    public void Fit_is_the_first_pick_and_pair_ok_every_pick(string[] remedies, double fit, double pairOk)
    {
        var scores = Grader.Grade(Case, Ls04.Input, Kept(remedies, [Case.Gold.KeyLines[0]]));
        Assert.Equal(fit, scores[Grader.Fit]);
        Assert.Equal(pairOk, scores[Grader.PairOk]);
    }

    [Fact]
    public void Grounding_counts_cited_key_lines()
    {
        var (c, input) = Repo.Load().Cases.First(x => x.Case.Evidence.Any(l => !x.Case.Gold.KeyLines.Contains(l.Id)));
        var other = c.Evidence.Select(l => l.Id).First(id => !c.Gold.KeyLines.Contains(id));
        var scores = Grader.Grade(c, input, Kept([c.Gold.Best[0]], [c.Gold.KeyLines[0], other]));
        Assert.Equal(1, scores[Grader.Grounded]);
        Assert.Equal(0.5, scores[Grader.Precision]);
    }

    [Fact]
    public void An_answer_not_kept_fails_and_has_no_precision_or_numbers()
    {
        var dropped = Kept([], []) with { Status = LensStatus.Inconclusive };
        var scores = Grader.Grade(Case, Ls04.Input, dropped);
        Assert.All(new[] { Grader.Fit, Grader.Kept, Grader.PairOk, Grader.Grounded }, m => Assert.Equal(0, scores[m]));
        Assert.False(scores.ContainsKey(Grader.Precision));
        Assert.False(scores.ContainsKey(Grader.NumbersExact));
    }

    private static SelectionResult Kept(IReadOnlyList<string> remedies, IReadOnlyList<string> evidence) =>
        new(LensStatus.Completed, remedies, "P5 answered when asked.", evidence, 1, null, null, "m", "m", 1);
}
