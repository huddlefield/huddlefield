using System.Diagnostics;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace Huddlefield.Evals.Tests;

public sealed class SelectionEvalTests : IDisposable
{
    private static readonly Repo Repo = Repo.Load();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "huddlefield-evals-tests-" + Guid.NewGuid().ToString("N"));

    private static IReadOnlyList<(EvalCase Case, Core.SelectionInput Input)> Two => [.. Repo.Cases.Take(2)];

    [Fact]
    public async Task Oracle_answers_score_full_marks()
    {
        await Baselines.ScoreAsync(Repo.Selection, Repo.Cases, (c, _) => Baselines.Oracle(c), _folder, TestContext.Current.CancellationToken);
        Assert.All(Metrics(), m => Assert.Equal(1.0, m.Value!["mean"]!.GetValue<double>()));
    }

    [Fact]
    public async Task Always_picking_the_first_remedy_fits_less_than_half()
    {
        await Baselines.ScoreAsync(Repo.Selection, Repo.Cases, (_, i) => Baselines.Null(i), _folder, TestContext.Current.CancellationToken);
        Assert.True(Metrics()[Grader.Fit]!["mean"]!.GetValue<double>() < 0.5);
    }

    [Fact]
    public async Task Each_rep_writes_a_row_and_a_trace_and_a_rerun_resumes()
    {
        var calls = 0;
        var eval = Eval((c, _) =>
        {
            Interlocked.Increment(ref calls);
            return Answer(c, Repo.Selection.Model);
        });

        await eval.RunAsync(Two, 2, _folder, TestContext.Current.CancellationToken);
        var (ran, errors) = await eval.RunAsync(Two, 3, _folder, TestContext.Current.CancellationToken);

        Assert.Equal((2, 0), (ran, errors));
        Assert.Equal(6, calls);
        var rows = SelectionEval.ResultRows(Path.Combine(_folder, SelectionEval.ResultsFile)).ToList();
        Assert.Equal(6, rows.Count);
        var row = rows[0];
        Assert.Equal(Repo.Selection.Model, row["model"]!.GetValue<string>());
        Assert.StartsWith("<selection_input>", row["prompt"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Null(row["explanation"]);
        Assert.True(File.Exists(Path.Combine(_folder, SelectionEval.TracesFolder, $"{Two[0].Case.Id}_rep3.json")));
    }

    [Fact]
    public async Task A_half_written_last_row_is_run_again()
    {
        await Eval((c, _) => Answer(c, Repo.Selection.Model)).RunAsync(Two, 1, _folder, TestContext.Current.CancellationToken);
        var results = Path.Combine(_folder, SelectionEval.ResultsFile);
        var lines = File.ReadAllLines(results);
        File.WriteAllText(results, lines[0] + "\n" + lines[1][..20]);

        var (ran, _) = await Eval((c, _) => Answer(c, Repo.Selection.Model)).RunAsync(Two, 1, _folder, TestContext.Current.CancellationToken);

        Assert.Equal(1, ran);
        Assert.Equal(2, SelectionEval.ResultRows(results).Count());
    }

    public static TheoryData<string> Failures => ["exception", "timeout", "served_model_mismatch"];

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task A_rep_that_cannot_be_scored_goes_to_errors_not_results(string failureClass)
    {
        var eval = Eval(async (c, ct) =>
        {
            switch (failureClass)
            {
                case "exception":
                    throw new HttpRequestException("boom");
                case "timeout":
                    await Task.Delay(Timeout.Infinite, ct);
                    throw new UnreachableException();
                default:
                    return await Answer(c, "another-model");
            }
        });

        var (_, errors) = await eval.RunAsync(Two, 1, _folder, TestContext.Current.CancellationToken);

        Assert.Equal(2, errors);
        Assert.Empty(SelectionEval.ResultRows(Path.Combine(_folder, SelectionEval.ResultsFile)));
        var error = SelectionEval.ResultRows(Path.Combine(_folder, SelectionEval.ErrorsFile)).First();
        Assert.Equal(failureClass, error["failure_class"]!.GetValue<string>());
        Assert.DoesNotContain("boom", error.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Errors_stay_when_their_rep_later_scores()
    {
        await Eval((_, _) => throw new HttpRequestException("boom")).RunAsync(Two, 1, _folder, TestContext.Current.CancellationToken);
        await Eval((c, _) => Answer(c, Repo.Selection.Model)).RunAsync(Two, 1, _folder, TestContext.Current.CancellationToken);
        var lines = Summary.Write(_folder, "sonnet", Repo.Selection.Model, Repo.Selection.Version);

        Assert.Equal(2, SelectionEval.ResultRows(Path.Combine(_folder, SelectionEval.ErrorsFile)).Count());
        var summary = JsonNode.Parse(File.ReadAllText(Path.Combine(_folder, Summary.FileName)))!;
        Assert.Equal(0, summary["unscored"]!.GetValue<int>());
        Assert.Equal(2, summary["errors_without_usage"]!.GetValue<int>());
        Assert.DoesNotContain(lines, l => l.Contains("unscored", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_folder_of_another_selection_version_is_refused()
    {
        await Eval((c, _) => Answer(c, Repo.Selection.Model)).RunAsync(Two, 1, _folder, TestContext.Current.CancellationToken);
        var results = Path.Combine(_folder, SelectionEval.ResultsFile);
        var rows = SelectionEval.ResultRows(results).ToList();
        rows[0]["meta"]!["selection_version"] = Repo.Selection.Version + 1;
        File.WriteAllLines(results, rows.Select(r => r.ToJsonString()));

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Eval((c, _) => Answer(c, Repo.Selection.Model)).RunAsync(Two, 2, _folder, TestContext.Current.CancellationToken));
        Assert.Contains("--variant", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(new[] { 1.0, 1.0, 1.0 }, 1.0, 0.0)]
    [InlineData(new[] { 0.5 }, 0.5, 0.0)]
    [InlineData(new[] { 0.0, 1.0 }, 0.5, 0.98)]
    public void The_interval_counts_cases_not_reps(double[] perCase, double mean, double half)
    {
        var (m, h) = Summary.Interval(perCase);
        Assert.Equal(mean, m, 4);
        Assert.Equal(half, h, 4);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static SelectionEval Eval(Func<EvalCase, CancellationToken, Task<ChatResponse>> answer) =>
        new(Repo.Selection, c => new ScriptedChatClient(ct => answer(c, ct)), TimeSpan.FromMilliseconds(500), 4);

    // The case's first remedy and first line: a valid answer for any case.
    private static Task<ChatResponse> Answer(EvalCase c, string modelId) =>
        Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Baselines.Null(Repo.Cases.First(x => x.Case.Id == c.Id).Input)))
        {
            ModelId = modelId,
            FinishReason = ChatFinishReason.Stop,
        });

    private JsonObject Metrics() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(_folder, Summary.FileName)))!["metrics"]!.AsObject();
}
