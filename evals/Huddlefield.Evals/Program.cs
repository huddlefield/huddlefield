using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Huddlefield.Core;
using Huddlefield.Llm;

namespace Huddlefield.Evals;

/// <summary>
/// <c>dotnet run --project evals/Huddlefield.Evals -- &lt;command&gt;</c>:
/// <list type="bullet">
/// <item><c>selection [--reps 3] [--limit N | --cases id,id] [--variant baseline|vN] [--model name] [--timeout-s 300] [--concurrency 4]</c>:
/// the paid run on the Claude API, judged by <c>evals/selection/judge/</c>, into
/// <c>.claude/hillclimb/selection/&lt;variant&gt;/</c>.</item>
/// <item><c>judge-check</c>: the paid calibration of the judge on <c>evals/selection/judge/checks.json</c>.</item>
/// <item><c>gate [--lens-tests passed]</c>: the paid eval gate against <c>evals/selection/baseline.json</c>, into
/// <c>evals/gate/last.json</c> (ADR 0014); <c>gate-check</c>: the free check of that record.</item>
/// <item><c>null</c>: the null and oracle scores, offline.</item>
/// <item><c>cases-md</c>: regenerates <c>evals/selection/cases.md</c>.</item>
/// </list>
/// </summary>
internal static partial class Program
{
    private const string Usage = """
        Usage: dotnet run --project evals/Huddlefield.Evals -- <command>
          selection [--reps 3] [--limit N | --cases id,id] [--variant baseline|vN] [--model name] [--timeout-s 300] [--concurrency 4]
                    Paid: runs remedy selection on the Claude API (HUDDLEFIELD_ANTHROPIC_API_KEY), and the judge on each kept answer.
          judge-check
                    Paid: runs the judge on the hand-written checks in evals/selection/judge/checks.json.
          gate [--lens-tests passed | --preflight]
                    Paid: the selection eval on today's files against evals/selection/baseline.json, into evals/gate/last.json.
                    Run it through scripts/eval-gate.ps1, which runs the live lens tests first. --preflight (free) only
                    checks the baseline and the clean tree.
          gate-check
                    Free: whether evals/gate/last.json passed on today's prompt files (the pre-push hook runs it for v* tags).
          null      Offline: the null (first remedy, first line) and oracle (gold) scores.
          cases-md  Regenerates evals/selection/cases.md from the case files.
        """;

    private const string BaselineFile = "baseline.json";

    // The gate's exit codes beside 0 (passed) and 1 (any error), apart so a script can tell a regression from a crash.
    private const int Unscored = 2;
    private const int BaselineOutOfDate = 3;
    private const int ScoreDropped = 4;

    private const int DefaultTimeoutSeconds = 300;

    // The flags selection reads; any other is rejected, so a misspelt --reps doesn't silently run the default.
    private static readonly string[] SelectionFlags = ["reps", "limit", "cases", "variant", "model", "timeout-s", "concurrency"];

    [GeneratedRegex(@"^(baseline|v\d{1,3})\z", RegexOptions.CultureInvariant)]
    private static partial Regex VariantPattern();

    public static async Task<int> Main(string[] args)
    {
        using var cancel = new CancellationTokenSource();
        ConsoleCancelEventHandler stop = (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
        };
        Console.CancelKeyPress += stop;
        try
        {
            return await RunAsync(args, cancel.Token).ConfigureAwait(false);
        }
        finally
        {
            Console.CancelKeyPress -= stop;
        }
    }

    // Main without the Ctrl+C wiring, so tests can call it.
    internal static async Task<int> RunAsync(string[] args, CancellationToken cancellationToken)
    {
        try
        {
            // Only selection takes flags; a stray one after another known command is a typo, not something to ignore
            // (M5 close). An unknown command falls through to the usage text.
            if (args.Length > 1 && args[0] is "judge-check" or "null" or "cases-md" or "gate-check")
            {
                return Fail($"'{args[0]}' takes no options.\n{Usage}");
            }

            return args.FirstOrDefault() switch
            {
                "selection" => await SelectionAsync(Options(args.Skip(1)), cancellationToken).ConfigureAwait(false),
                "gate" => await GateAsync(args[1..], cancellationToken).ConfigureAwait(false),
                "gate-check" => GateCheck(),
                "judge-check" => await JudgeCheckAsync(cancellationToken).ConfigureAwait(false),
                "null" => await NullAsync(cancellationToken).ConfigureAwait(false),
                "cases-md" => CasesMd(),
                _ => Fail(Usage),
            };
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IOException or InvalidOperationException or System.Text.Json.JsonException)
        {
            return Fail(ex.Message);
        }
        catch (OperationCanceledException)
        {
            return Fail("Stopped; run the same command again to resume.");
        }
    }

    private static async Task<int> SelectionAsync(Dictionary<string, string> options, CancellationToken cancellationToken)
    {
        var repo = Repo.Load();
        var reps = Int(options, "reps", 3);
        var variant = options.GetValueOrDefault("variant", "baseline");
        if (!VariantPattern().IsMatch(variant))
        {
            throw new ArgumentException($"--variant must be baseline or v1, v2…, not '{variant}'.");
        }

        var modelName = options.GetValueOrDefault("model", repo.ModelName);
        var model = repo.Models.Find(modelName) ?? throw new ArgumentException($"No model '{modelName}' in lenses/models.json ({repo.Models.Names}).");
        var selection = repo.Selection with { Model = model.Id };
        var cases = Pick(repo.Cases, options);
        var timeout = TimeSpan.FromSeconds(Int(options, "timeout-s", DefaultTimeoutSeconds));

        var folder = Path.Combine(FlowFolder(repo), variant);
        var errors = await RunSelectionAsync(repo, selection, model, cases, reps, folder, timeout, Int(options, "concurrency", AnalysisPipeline.MaxParallelLensCalls), cancellationToken)
            .ConfigureAwait(false);
        return errors > 0 ? 2 : 0;
    }

    private static string FlowFolder(Repo repo) => Path.Combine(repo.Root, ".claude", "hillclimb", "selection");

    // The paid run and its summary; returns the reps that went to errors.jsonl in this run.
    private static async Task<int> RunSelectionAsync(Repo repo, SelectionDefinition selection, ModelEntry model, IReadOnlyList<(EvalCase Case, SelectionInput Input)> cases,
        int reps, string folder, TimeSpan timeout, int concurrency, CancellationToken cancellationToken)
    {
        WriteState(FlowFolder(repo));
        using var client = ChatClientFactory.Create();
        Console.WriteLine($"Running {cases.Count} cases × {reps} reps on {model.Id} into {folder}");
        var judge = new SelectionJudge(repo.Judge, client);
        var eval = new SelectionEval(selection, _ => client, timeout, concurrency, judge);
        var (ran, errors) = await eval.RunAsync(cases, reps, folder, cancellationToken).ConfigureAwait(false);
        Console.WriteLine($"Ran {ran} reps, {errors} to errors.jsonl.");
        foreach (var line in Summary.Write(folder, model.Name, model.Id, selection.Version, repo.JudgeModelName))
        {
            Console.WriteLine(line);
        }

        return errors;
    }

    // Paid: the selection eval on today's committed files, compared with the baseline (ADR 0014). Only with
    // --lens-tests passed (scripts/eval-gate.ps1) is evals/gate/last.json written; a plain run prints the comparison only,
    // so it can't replace a passing record with one gate-check refuses.
    private static async Task<int> GateAsync(string[] args, CancellationToken cancellationToken)
    {
        // --preflight (free) runs only the checks below that can refuse, so scripts/eval-gate.ps1 stops before paying for
        // the live lens tests.
        var (record, preflight) = args switch
        {
            [] => (false, false),
            ["--lens-tests", "passed"] => (true, false),
            ["--preflight"] => (false, true),
            _ => throw new ArgumentException($"gate takes only --lens-tests passed or --preflight (scripts/eval-gate.ps1 sets them).\n{Usage}"),
        };
        var repo = Repo.Load();
        var baseline = Gate.ReadObject(Path.Combine(repo.SelectionEvalFolder, BaselineFile));
        if (Gate.Mismatch(baseline, repo.Selection.Model, repo.Selection.Version, repo.Judge.Model, repo.Judge.Version, repo.Cases.Count) is { } why)
        {
            Fail(why);
            return BaselineOutOfDate;
        }

        // The record covers a commit: uncommitted code (src/ isn't hashed) or prompt files would make it describe
        // something else. Only the record itself may differ.
        var dirty = (Git.Run(repo.Root, "status", "--porcelain", "--", ".", $":(exclude){Gate.RecordPath.Replace('\\', '/')}")
            ?? throw new InvalidOperationException("The eval gate needs git and a git checkout.")).Trim();
        if (dirty.Length > 0)
        {
            throw new InvalidOperationException($"Commit or stash your changes before the eval gate:\n{dirty}");
        }

        if (preflight)
        {
            Console.WriteLine("Gate preflight passed: the baseline matches and the tree is clean.");
            return 0;
        }

        var hash = Gate.InputsHash(repo.Root);
        var commit = Git.Run(repo.Root, "rev-parse", "HEAD")?.Trim() is { Length: > 0 } head ? head : "unknown";
        var reps = baseline["reps"]?.GetValue<int>() ?? 3;
        var model = repo.Models.Find(repo.ModelName)!;
        // A stopped run resumes this folder; a finished one is moved aside below, so running the gate again takes a new sample.
        var folder = Path.Combine(FlowFolder(repo), "gate", $"{hash[..12]}-{commit[..Math.Min(12, commit.Length)]}");
        await RunSelectionAsync(repo, repo.Selection, model, repo.Cases, reps, folder, TimeSpan.FromSeconds(DefaultTimeoutSeconds),
            AnalysisPipeline.MaxParallelLensCalls, cancellationToken).ConfigureAwait(false);
        var summary = Gate.ReadObject(Path.Combine(folder, Summary.FileName));
        if (summary["unscored"]?.GetValue<int>() is > 0 and var unscored)
        {
            Fail($"{unscored} rep(s) unscored: run the gate again to retry them. No gate record written.");
            return Unscored;
        }

        var verdicts = Gate.Compare(baseline, summary);
        Console.WriteLine("Gate: metric, baseline, floor, run");
        foreach (var v in verdicts)
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  {v.Id,-15} {v.Baseline,6:P0} {v.Floor,6:P0} {(v.Run is { } r ? r.ToString("P0", CultureInfo.InvariantCulture) : "missing"),6}  {(v.Ok ? "ok" : "DROPPED")}"));
        }

        var finished = $"{folder}-{DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}";
        Directory.Move(folder, finished);
        var passed = verdicts.All(v => v.Ok);
        if (!record)
        {
            Console.WriteLine($"{(passed ? "Passed" : "FAILED")}; results in {finished}. No record written: run scripts/eval-gate.ps1 for one.");
            return passed ? 0 : ScoreDropped;
        }

        var cost = (summary["estimated_cost_usd"]?.GetValue<double>() ?? 0) + (summary["judge_estimated_cost_usd"]?.GetValue<double>() ?? 0);
        Gate.WriteRecord(repo.Root, new GateRecord(DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), commit, hash, model.Id, reps,
            "passed", passed, verdicts, Math.Round(cost, 4)));
        Console.WriteLine($"{(passed ? "Passed" : "FAILED")}; results in {finished}; wrote {Gate.RecordPath}. Commit it with the change it covers.");
        return passed ? 0 : ScoreDropped;
    }

    // Free: whether evals/gate/last.json passed on today's prompt files; the pre-push hook runs it for v* tags. Reads
    // only the record and the tracked files, so a lens that fails to load can't hide the gate's verdict.
    private static int GateCheck()
    {
        var (ok, message) = Gate.Check(Repo.FindRoot());
        if (!ok)
        {
            return Fail(message);
        }

        Console.WriteLine(message);
        return 0;
    }

    private static async Task<int> JudgeCheckAsync(CancellationToken cancellationToken)
    {
        var repo = Repo.Load();
        var checks = JudgeChecks.Load(repo.JudgeFolder, repo.Cases);
        var results = Path.Combine(repo.Root, ".claude", "hillclimb", "selection", "judge-check", $"v{repo.Judge.Version}.jsonl");
        using var client = ChatClientFactory.Create();
        Console.WriteLine($"Judging {checks.Count} checks on {repo.Judge.Model} into {results}");
        var (lines, disagreements) = await JudgeChecks.RunAsync(new SelectionJudge(repo.Judge, client), repo.JudgeModelName, checks, results, cancellationToken)
            .ConfigureAwait(false);
        foreach (var line in lines)
        {
            Console.WriteLine(line);
        }

        return disagreements > 0 ? 2 : 0;
    }

    private static async Task<int> NullAsync(CancellationToken cancellationToken)
    {
        var repo = Repo.Load();
        var scratch = Path.Combine(Path.GetTempPath(), "huddlefield-evals-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var (name, answer) in new (string, Func<EvalCase, SelectionInput, string>)[] { ("null", (_, i) => Baselines.Null(i)), ("oracle", (c, _) => Baselines.Oracle(c)) })
            {
                foreach (var line in await Baselines.ScoreAsync(repo.Selection, repo.Cases, answer, Path.Combine(scratch, name), cancellationToken).ConfigureAwait(false))
                {
                    Console.WriteLine(line);
                }
            }
        }
        finally
        {
            // The folder may not exist when scoring failed first, and a failed delete (a file still held open on Windows)
            // mustn't hide the real error; it's a temp folder, so leaving it is harmless.
            try
            {
                if (Directory.Exists(scratch))
                {
                    Directory.Delete(scratch, recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await Console.Error.WriteLineAsync($"Note: couldn't delete {scratch}: {ex.Message}").ConfigureAwait(false);
            }
        }

        return 0;
    }

    private static int CasesMd()
    {
        var repo = Repo.Load();
        var path = Path.Combine(repo.SelectionEvalFolder, CasesMarkdown.FileName);
        File.WriteAllText(path, CasesMarkdown.Render(repo.Cases));
        Console.WriteLine($"Wrote {path}");
        return 0;
    }

    // --limit takes cases round-robin across entries, so a small pilot still sees every entry.
    internal static IReadOnlyList<(EvalCase Case, SelectionInput Input)> Pick(IReadOnlyList<(EvalCase Case, SelectionInput Input)> cases, IReadOnlyDictionary<string, string> options)
    {
        if (options.TryGetValue("cases", out var ids))
        {
            var wanted = ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var unknown = wanted.Where(id => cases.All(c => c.Case.Id != id)).ToList();
            return unknown.Count > 0
                ? throw new ArgumentException($"No case {string.Join(", ", unknown)}.")
                : [.. cases.Where(c => wanted.Contains(c.Case.Id, StringComparer.Ordinal))];
        }

        if (!options.ContainsKey("limit"))
        {
            return cases;
        }

        return [.. cases.GroupBy(c => c.Case.EntryId, StringComparer.Ordinal)
            .SelectMany(g => g.Select((c, i) => (c, i)))
            .OrderBy(x => x.i)
            .Take(Int(options, "limit", cases.Count))
            .Select(x => x.c)];
    }

    // The report builder's metric list; written once, so a later hand edit stays.
    private static void WriteState(string flow)
    {
        var path = Path.Combine(flow, "_state.json");
        if (File.Exists(path))
        {
            return;
        }

        Directory.CreateDirectory(flow);
        var state = new JsonObject
        {
            ["metrics"] = new JsonArray([.. Grader.Metrics.Select(m => (JsonNode?)new JsonObject { ["id"] = m.Id, ["label"] = m.Label, ["kind"] = m.Kind })]),
            ["perf_fields"] = new JsonArray("latency_s", "usage.input_tokens", "usage.output_tokens", "meta.attempts"),
        };
        File.WriteAllText(path, state.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) + "\n");
    }

    internal static Dictionary<string, string> Options(IEnumerable<string> args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        using var e = args.GetEnumerator();
        while (e.MoveNext())
        {
            var name = e.Current.StartsWith("--", StringComparison.Ordinal) ? e.Current[2..] : throw new ArgumentException($"Unexpected '{e.Current}'.\n{Usage}");
            if (!SelectionFlags.Contains(name, StringComparer.Ordinal))
            {
                throw new ArgumentException($"Unknown option '--{name}'.\n{Usage}");
            }

            options[name] = e.MoveNext() ? e.Current : throw new ArgumentException($"--{name} needs a value.");
        }

        if (options.ContainsKey("limit") && options.ContainsKey("cases"))
        {
            throw new ArgumentException("Use --limit or --cases, not both.");
        }

        return options;
    }

    private static int Int(IReadOnlyDictionary<string, string> options, string name, int fallback) =>
        !options.TryGetValue(name, out var text) ? fallback
        : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0 ? value
        : throw new ArgumentException($"--{name} must be a whole number above 0, not '{text}'.");

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }
}
