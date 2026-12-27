using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Huddlefield.Core;
using Huddlefield.Llm;

namespace Huddlefield.Evals;

/// <summary>
/// Sums up a variant folder: per metric the mean over cases (each case the mean of its reps that have the metric) with a
/// 95% interval clustered by case, tokens over every call (failed ones too: they are paid), the estimated cost, and the
/// errors. A timeout or exception has no usage (the runner can't see a cancelled call's tokens), so those are counted
/// apart and the cost is a floor. Writes <c>summary.json</c> and returns the lines to print.
/// </summary>
internal static class Summary
{
    public const string FileName = "summary.json";

    /// <param name="judgeModelName">The judge's model name in the catalog, for its cost; null when no judge ran.</param>
    public static IReadOnlyList<string> Write(string folder, string modelName, string modelId, int selectionVersion, string? judgeModelName = null)
    {
        var rows = SelectionEval.ResultRows(Path.Combine(folder, SelectionEval.ResultsFile)).ToList();
        var errors = SelectionEval.ResultRows(Path.Combine(folder, SelectionEval.ErrorsFile)).ToList();

        var metrics = new JsonObject();
        var lines = new List<string> { $"{Path.GetFileName(folder)}: {rows.Count} scored reps, {errors.Count} errors, model {modelId}, selection v{selectionVersion}" };
        foreach (var (id, label, _) in Grader.Metrics)
        {
            var perCase = rows.Where(r => r["grade"]?[id] is not null)
                .GroupBy(r => r["prompt_id"]!.GetValue<string>(), StringComparer.Ordinal)
                .Select(g => g.Average(r => r["grade"]![id]!.GetValue<double>()))
                .ToList();
            if (perCase.Count == 0)
            {
                continue;
            }

            var (mean, half) = Interval(perCase);
            metrics[id] = new JsonObject { ["mean"] = Round(mean), ["ci95"] = Round(half), ["cases"] = perCase.Count };
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"  {label,-15} {mean,6:P0} ± {half:P0}  ({perCase.Count} cases)"));
        }

        var (usage, cost) = Tokens(rows.Concat(errors), "usage", modelName, "tokens", lines);
        var (judgeUsage, judgeCost) = judgeModelName is null ? (null, null) : Tokens(rows.Concat(errors), "judge_usage", judgeModelName, "judge tokens", lines);
        var done = SelectionEval.Done(Path.Combine(folder, SelectionEval.ResultsFile));
        var open = errors.Where(e => !done.Contains((e["prompt_id"]!.GetValue<string>(), e["rep"]!.GetValue<int>()))).ToList();
        // A cancelled or thrown call reports no usage: the selection call's, or the judge's for judge_timeout and judge_exception.
        var noUsage = errors.Count(e => e["failure_class"]?.GetValue<string>() is { } f
            && (f.EndsWith("timeout", StringComparison.Ordinal) || f.EndsWith("exception", StringComparison.Ordinal)));
        if (noUsage > 0)
        {
            lines.Add($"  {noUsage} failed call(s) without usage (timeout or exception): their tokens are not in the cost");
        }

        foreach (var group in open.GroupBy(e => e["failure_class"]?.GetValue<string>() ?? "unknown", StringComparer.Ordinal))
        {
            lines.Add($"  unscored ({group.Key}): {string.Join(", ", group.Select(e => $"{e["prompt_id"]}#{e["rep"]}"))}");
        }

        var summary = new JsonObject
        {
            ["model"] = modelId,
            ["selection_version"] = selectionVersion,
            ["scored_reps"] = rows.Count,
            ["errors"] = errors.Count,
            ["unscored"] = open.Count,
            ["errors_without_usage"] = noUsage,
            ["metrics"] = metrics,
            ["usage"] = usage,
            ["estimated_cost_usd"] = cost is { } usd ? Math.Round(usd, 4) : null,
            ["judge_usage"] = judgeUsage,
            ["judge_estimated_cost_usd"] = judgeCost is { } judgeUsd ? Math.Round(judgeUsd, 4) : null,
        };
        File.WriteAllText(Path.Combine(folder, FileName), summary.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n", Encoding.UTF8);
        return lines;
    }

    // Sums one usage field over the rows, adds the line to print and returns the totals and the estimated cost.
    private static (JsonObject Usage, decimal? Cost) Tokens(IEnumerable<JsonObject> rows, string field, string modelName, string label, List<string> lines)
    {
        var all = rows.Select(r => r[field]).OfType<JsonObject>().ToList();
        long Sum(string name) => all.Sum(u => u[name]?.GetValue<long>() ?? 0);
        var (input, output, read, write) = (Sum("input_tokens"), Sum("output_tokens"), Sum("cache_read_input_tokens"), Sum("cache_creation_input_tokens"));
        var cost = ModelPrices.Cost(modelName, new LensUsage(input + read + write, read, write, output));
        lines.Add(string.Create(CultureInfo.InvariantCulture,
            $"  {label}: {input} in, {read} cache read, {write} cache write, {output} out; estimated cost {(cost is { } c ? c.ToString("$0.0000", CultureInfo.InvariantCulture) : "unknown")}"));
        var usage = new JsonObject { ["input_tokens"] = input, ["output_tokens"] = output, ["cache_read_input_tokens"] = read, ["cache_creation_input_tokens"] = write };
        return (usage, cost);
    }

    /// <summary>The mean of the per-case means and the half-width of its 95% interval, 1.96·s/√k with s the sample SD
    /// over the k cases: reps of one case aren't independent, so the case is the unit. Zero width for a single case.</summary>
    internal static (double Mean, double HalfWidth) Interval(IReadOnlyList<double> perCase)
    {
        var mean = perCase.Average();
        if (perCase.Count < 2)
        {
            return (mean, 0);
        }

        var variance = perCase.Sum(v => (v - mean) * (v - mean)) / (perCase.Count - 1);
        return (mean, 1.96 * Math.Sqrt(variance / perCase.Count));
    }

    private static double Round(double value) => Math.Round(value, 4);
}
