using System.Text.Json.Nodes;

namespace Huddlefield.Evals.Tests;

public sealed class GateTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "huddlefield-gate-" + Guid.NewGuid().ToString("N"));

    public GateTests()
    {
        Assert.NotNull(Git.Run(Path.GetTempPath(), "init", "-q", _root));
        Write("lenses/action-modes/prompt.md", "Describe moves.\n");
        Write("playbook/entry.json", "{}\n");
        Write("evals/selection/baseline.json", "{}\n");
    }

    public void Dispose()
    {
        // git marks its object files read-only, which Directory.Delete refuses on Windows.
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, recursive: true);
    }

    private static JsonObject Baseline(double mean, double ci95) => new()
    {
        ["model"] = "claude-sonnet-5-5",
        ["selection_version"] = 1,
        ["judge_model"] = "claude-opus-5-5",
        ["judge_version"] = 2,
        ["cases"] = 24,
        ["metrics"] = new JsonObject { ["fit"] = new JsonObject { ["mean"] = mean, ["ci95"] = ci95 } },
    };

    private static JsonObject Run(double? mean) => new()
    {
        ["metrics"] = mean is { } m ? new JsonObject { ["fit"] = new JsonObject { ["mean"] = m } } : new JsonObject(),
    };

    [Theory]
    [InlineData(0.50, 0.20, 0.50, true)]   // equal
    [InlineData(0.50, 0.20, 0.30, true)]   // right on the floor
    [InlineData(0.50, 0.20, 0.2999, false)] // just below it
    [InlineData(1.00, 0.00, 0.98, true)]   // no spread: the 0.02 minimum margin
    [InlineData(1.00, 0.00, 0.97, false)]  // no spread, dropped 0.03
    [InlineData(0.50, 0.20, 0.90, true)]   // a rise never fails
    public void A_metric_drops_below_mean_minus_the_larger_of_ci95_and_002(double mean, double ci95, double run, bool ok)
    {
        Assert.Equal(ok, Assert.Single(Gate.Compare(Baseline(mean, ci95), Run(run))).Ok);
    }

    [Fact]
    public void A_metric_the_run_lacks_counts_as_dropped()
    {
        var verdict = Assert.Single(Gate.Compare(Baseline(0.5, 0.2), Run(null)));
        Assert.False(verdict.Ok);
        Assert.Null(verdict.Run);
    }

    [Theory]
    [InlineData("claude-opus-5-5", 1, "claude-opus-5-5", 2, 24, "model")]
    [InlineData("claude-sonnet-5-5", 2, "claude-opus-5-5", 2, 24, "selection_version")]
    [InlineData("claude-sonnet-5-5", 1, "claude-sonnet-5-5", 2, 24, "judge_model")]
    [InlineData("claude-sonnet-5-5", 1, "claude-opus-5-5", 3, 24, "judge_version")]
    [InlineData("claude-sonnet-5-5", 1, "claude-opus-5-5", 2, 25, "cases")]
    public void A_changed_model_version_or_case_count_needs_a_new_baseline(string model, int selection, string judgeModel, int judge, int cases, string field)
    {
        var why = Gate.Mismatch(Baseline(0.5, 0.2), model, selection, judgeModel, judge, cases);
        Assert.NotNull(why);
        Assert.Contains(field, why, StringComparison.Ordinal);
    }

    [Fact]
    public void A_field_missing_from_the_baseline_is_called_missing()
    {
        var baseline = Baseline(0.5, 0.2);
        baseline.Remove("cases");
        Assert.Contains("cases is missing", Gate.Mismatch(baseline, "claude-sonnet-5-5", 1, "claude-opus-5-5", 2, 24), StringComparison.Ordinal);
    }

    [Fact]
    public void A_tracked_input_missing_on_disk_stops_the_hash()
    {
        File.Delete(Path.Combine(_root, "playbook", "entry.json"));
        Assert.Throws<InvalidDataException>(() => Gate.InputsHash(_root));
    }

    [Fact]
    public void A_non_ascii_file_name_is_hashed()
    {
        var before = Gate.InputsHash(_root);
        Write("lenses/action-modes/fixtures/Müller.md", "x\n");
        var with = Gate.InputsHash(_root);
        Assert.NotEqual(before, with);
        Write("lenses/action-modes/fixtures/Müller.md", "y\n");
        Assert.NotEqual(with, Gate.InputsHash(_root));
    }

    [Fact]
    public void A_matching_baseline_can_be_compared()
    {
        Assert.Null(Gate.Mismatch(Baseline(0.5, 0.2), "claude-sonnet-5-5", 1, "claude-opus-5-5", 2, 24));
    }

    [Fact]
    public void The_inputs_hash_ignores_line_endings_and_changes_with_content()
    {
        var lf = Gate.InputsHash(_root);
        Write("lenses/action-modes/prompt.md", "Describe moves.\r\n");
        Assert.Equal(lf, Gate.InputsHash(_root));
        Write("lenses/action-modes/prompt.md", "Describe the moves.\n");
        Assert.NotEqual(lf, Gate.InputsHash(_root));
    }

    [Fact]
    public void The_inputs_hash_counts_tracked_input_files_only()
    {
        var before = Gate.InputsHash(_root);
        Write("evals/gate/last.json", "{}\n");
        Write("src/Code.cs", "class C;\n");
        Write("lenses/action-modes/notes.tmp", "scratch\n", track: false);
        Assert.Equal(before, Gate.InputsHash(_root));
        Assert.NotNull(Git.Run(_root, "mv", "playbook/entry.json", "playbook/other.json"));
        Assert.NotEqual(before, Gate.InputsHash(_root));
    }

    [Fact]
    public void Check_without_a_record_says_so()
    {
        var (ok, message) = Gate.Check(_root);
        Assert.False(ok);
        Assert.Contains("No eval gate record", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "passed", false, true, "passed on")]
    [InlineData(false, "passed", false, false, "failed: fit")]
    [InlineData(true, "not run", false, false, "without the live lens tests")]
    [InlineData(true, "passed", true, false, "changed since")]
    public void Check_needs_a_passing_record_with_lens_tests_on_todays_files(bool passed, string lensTests, bool changeAfter, bool ok, string expected)
    {
        var verdict = new MetricVerdict("fit", 0.5, 0.3, passed ? 0.5 : 0.1, passed);
        Gate.WriteRecord(_root, new GateRecord("2026-11-17", "abc", Gate.InputsHash(_root), "claude-sonnet-5-5", 3, lensTests, passed, [verdict], 1.24));
        if (changeAfter)
        {
            Write("synthesis/prompt.md", "New.\n");
        }

        var (actualOk, message) = Gate.Check(_root);
        Assert.Equal(ok, actualOk);
        Assert.Contains(expected, message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("src/Huddlefield.Llm/Prompt.cs", "src/Huddlefield.Llm changed since")]
    [InlineData("src/Huddlefield.Core/LensChunking.cs", "src/Huddlefield.Core changed since")]
    [InlineData("src/Huddlefield.Privacy/Redactor.cs", "src/Huddlefield.Privacy changed since")]
    [InlineData("src/Huddlefield.Cli/Program.cs", null)]
    public void Check_warns_but_passes_when_model_input_code_changed_since_the_gate_commit(string changed, string? warning)
    {
        Write(changed, "class Before {}\n");
        Write("src/Huddlefield.Cli/Program.cs", "class Program {}\n");
        Commit();
        var head = Git.Run(_root, "rev-parse", "HEAD")!.Trim();
        Gate.WriteRecord(_root, new GateRecord("2026-11-18", head, Gate.InputsHash(_root), "claude-sonnet-5-5", 3, "passed", true, [], 1.24));
        Write(changed, "class Changed {}\n");
        Commit();

        var (ok, message) = Gate.Check(_root);
        Assert.True(ok);
        if (warning is null)
        {
            Assert.DoesNotContain("Warning", message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains(warning, message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("--output=x")]
    [InlineData("abc1234\n")]
    [InlineData("0123456789abcdef0123456789abcdef01234567")]
    public void Check_warns_but_passes_when_the_gate_commit_is_unknown(string commit)
    {
        Gate.WriteRecord(_root, new GateRecord("2026-11-18", commit, Gate.InputsHash(_root), "claude-sonnet-5-5", 3, "passed", true, [], 1.24));

        var (ok, message) = Gate.Check(_root);
        Assert.True(ok);
        Assert.Contains("isn't in this checkout", message, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_root, "x")));
    }

    private void Commit() =>
        Assert.NotNull(Git.Run(_root, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "c"));

    private void Write(string relative, string text, bool track = true)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        if (track)
        {
            Assert.NotNull(Git.Run(_root, "add", "--", relative));
        }
    }
}
