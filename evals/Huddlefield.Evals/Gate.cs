using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Huddlefield.Evals;

/// <summary>
/// The local eval gate (ADR 0014, Step 3 amendment). A paid run of the selection eval is compared with
/// <c>evals/selection/baseline.json</c> metric by metric, and the outcome is written to <c>evals/gate/last.json</c> with a
/// hash of the prompt files it ran on. <see cref="Check"/> (free) tells whether that record still covers the current
/// files; the pre-push hook refuses a <c>v*</c> tag when it doesn't. Merges are never blocked.
/// </summary>
internal static class Gate
{
    /// <summary>The record, relative to the repository root; outside the hashed folders, so writing it keeps it valid.</summary>
    public static readonly string RecordPath = Path.Combine("evals", "gate", "last.json");

    /// <summary>A metric with no measured spread (1.0 ± 0) may still move this much before it counts as dropped.</summary>
    public const double MinimumMargin = 0.02;

    /// <summary>The folders whose files the prompts and the eval are made of. Code in <c>src/</c> isn't hashed (ADR 0014).</summary>
    public static readonly string[] InputFolders = ["lenses", "playbook", "synthesis", Path.Combine("evals", "selection")];

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>SHA-256 over every git-tracked input file's path (with '/') and contents (CRLF as LF, so Windows and
    /// Linux checkouts agree), in ordinal path order, as lowercase hex. Only tracked files count, so ignored and
    /// untracked files on one machine can't make its hash differ from a clean checkout of the same commit.</summary>
    public static string InputsHash(string root)
    {
        var listed = Git.Run(root, ["ls-files", "-z", "--", .. InputFolders.Select(f => f.Replace('\\', '/'))])
            ?? throw new InvalidOperationException($"The eval gate needs git and a git checkout at {root}.");
        var files = listed.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(relative => (Path: Path.Combine(root, relative), Relative: relative))
            .OrderBy(f => f.Relative, StringComparer.Ordinal)
            .ToList();
        if (files.FirstOrDefault(f => !File.Exists(f.Path)) is { Relative: { } missing })
        {
            // Never hash around a file: the record would claim inputs it didn't see.
            throw new InvalidDataException($"Tracked input {missing} is missing on disk: restore or commit its deletion.");
        }
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (path, relative) in files)
        {
            var content = WithLf(File.ReadAllBytes(path));
            hash.AppendData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{relative}\n{content.Length}\n")));
            hash.AppendData(content);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>Why the baseline can't be compared with a run of today's files, or null when it can. Checked before the
    /// paid run: a deliberate change to the model, the selection call, the judge or the cases needs a new baseline.</summary>
    public static string? Mismatch(JsonObject baseline, string modelId, int selectionVersion, string judgeModelId, int judgeVersion, int cases)
    {
        var problems = new List<string>();
        void Same<T>(string field, T current) where T : IEquatable<T>
        {
            if (baseline[field] is not { } node)
            {
                problems.Add($"{field} is missing in the baseline, {current} now");
            }
            else if (!node.GetValue<T>().Equals(current))
            {
                problems.Add($"{field} is {node.GetValue<T>()} in the baseline, {current} now");
            }
        }

        Same("model", modelId);
        Same("selection_version", selectionVersion);
        Same("judge_model", judgeModelId);
        Same("judge_version", judgeVersion);
        Same("cases", cases);
        return problems.Count == 0 ? null
            : $"The baseline is out of date ({string.Join("; ", problems)}). Re-baseline with a paid run in the same PR.";
    }

    /// <summary>Per baseline metric: dropped when the run's mean is below the baseline mean minus
    /// max(baseline ci95, <see cref="MinimumMargin"/>). A metric the run didn't produce counts as dropped.</summary>
    public static IReadOnlyList<MetricVerdict> Compare(JsonObject baseline, JsonObject summary)
    {
        var verdicts = new List<MetricVerdict>();
        foreach (var (id, node) in baseline["metrics"]?.AsObject() ?? throw new InvalidDataException("The baseline has no metrics."))
        {
            var mean = node?["mean"]?.GetValue<double>() ?? throw new InvalidDataException($"The baseline's {id} has no mean.");
            var ci95 = node["ci95"]?.GetValue<double>() ?? throw new InvalidDataException($"The baseline's {id} has no ci95.");
            var floor = Math.Round(mean - Math.Max(ci95, MinimumMargin), 4);
            var run = summary["metrics"]?[id]?["mean"]?.GetValue<double>();
            verdicts.Add(new MetricVerdict(id, mean, floor, run, run is { } r && r >= floor - 1e-9));
        }

        return verdicts;
    }

    public static void WriteRecord(string root, GateRecord record)
    {
        var path = Path.Combine(root, RecordPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var metrics = new JsonObject();
        foreach (var v in record.Metrics)
        {
            metrics[v.Id] = new JsonObject { ["baseline"] = v.Baseline, ["floor"] = v.Floor, ["run"] = v.Run, ["ok"] = v.Ok };
        }

        var json = new JsonObject
        {
            ["$comment"] = "Written by the local eval gate (pwsh -NoProfile -File scripts/eval-gate.ps1, paid; ADR 0014). The pre-push hook refuses a v* tag unless this passed on today's prompt files.",
            ["date"] = record.Date,
            ["commit"] = record.Commit,
            ["inputs_sha256"] = record.InputsSha256,
            ["model"] = record.Model,
            ["reps"] = record.Reps,
            ["lens_live_tests"] = record.LensLiveTests,
            ["passed"] = record.Passed,
            ["metrics"] = metrics,
            ["estimated_cost_usd"] = record.EstimatedCostUsd,
        };
        File.WriteAllText(path, json.ToJsonString(Indented) + "\n", Encoding.UTF8);
    }

    /// <summary>Whether the record covers today's files: passed, with the lens tests, on the same inputs hash.</summary>
    public static (bool Ok, string Message) Check(string root)
    {
        var path = Path.Combine(root, RecordPath);
        if (!File.Exists(path))
        {
            return (false, $"No eval gate record ({RecordPath.Replace('\\', '/')}): run the gate first.");
        }

        var record = ReadObject(path);
        var date = record["date"]?.GetValue<string>() ?? "an unknown date";
        if (record["passed"]?.GetValue<bool>() != true)
        {
            var dropped = record["metrics"]?.AsObject().Where(m => m.Value?["ok"]?.GetValue<bool>() != true).Select(m => m.Key) ?? [];
            return (false, $"The last eval gate ({date}) failed: {string.Join(", ", dropped)} dropped below the baseline.");
        }

        if (record["lens_live_tests"]?.GetValue<string>() != "passed")
        {
            return (false, $"The last eval gate ({date}) ran without the live lens tests: run it through scripts/eval-gate.ps1.");
        }

        return record["inputs_sha256"]?.GetValue<string>() == InputsHash(root)
            ? (true, $"Eval gate passed on {date} for today's prompt files.{CodeWarning(root, record["commit"]?.GetValue<string>())}")
            : (false, $"The prompt files changed since the last passing eval gate ({date}): run the gate again.");
    }

    /// <summary>The code that builds, redacts and checks what reaches the model (calls, chunking and validation,
    /// redaction). It isn't hashed (ADR 0014), so a change since the gate's commit only warns: the record still passes,
    /// and the person tagging decides whether to run the gate again.</summary>
    public static readonly string[] WatchedCode = ["src/Huddlefield.Llm", "src/Huddlefield.Core", "src/Huddlefield.Privacy"];

    private static string CodeWarning(string root, string? commit)
    {
        var watched = string.Join(", ", WatchedCode);
        // Only a plain hex id (SHA-1 or SHA-256) goes to git, so a hand-edited record can't pass it an option.
        if (commit is null || !System.Text.RegularExpressions.Regex.IsMatch(commit, @"^[0-9a-f]{7,64}\z")
            || Git.Run(root, "cat-file", "-e", commit + "^{commit}") is null)
        {
            return $"\nWarning: the gate's commit ({commit ?? "none"}) isn't in this checkout, so changes to {watched} since then can't be checked.";
        }

        var changed = Git.Run(root, ["diff", "--name-only", commit, "--", .. WatchedCode]);
        if (changed is null)
        {
            return $"\nWarning: git couldn't compare {watched} with the gate's commit, so changes since then weren't checked.";
        }

        var projects = WatchedCode.Where(p => changed.Split('\n').Any(f => f.StartsWith(p + "/", StringComparison.Ordinal))).ToList();
        return projects.Count == 0 ? ""
            : $"\nWarning: {string.Join(", ", projects)} changed since the gate's commit ({commit[..Math.Min(12, commit.Length)]}); the gate didn't measure that. Run it again if the change affects what reaches the model.";
    }

    public static JsonObject ReadObject(string path) =>
        JsonNode.Parse(File.ReadAllText(path))?.AsObject() ?? throw new InvalidDataException($"{path} is empty.");

    // Drops each CR that comes right before an LF.
    private static byte[] WithLf(byte[] bytes)
    {
        var output = new List<byte>(bytes.Length);
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] != (byte)'\r' || i + 1 >= bytes.Length || bytes[i + 1] != (byte)'\n')
            {
                output.Add(bytes[i]);
            }
        }

        return [.. output];
    }
}
