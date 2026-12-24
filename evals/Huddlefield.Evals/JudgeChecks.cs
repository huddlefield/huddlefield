using System.Text.Json;
using System.Text.Json.Nodes;
using Huddlefield.Core;

namespace Huddlefield.Evals;

/// <summary>
/// The judge's calibration set, <c>evals/selection/judge/checks.json</c>: hand-written answers to real cases with the
/// verdicts a coach would give. <c>judge-check</c> runs the judge on each and counts where it disagrees, before any of its
/// scores are trusted.
/// </summary>
internal static class JudgeChecks
{
    public const string FileName = "checks.json";

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    internal sealed record Expected(bool BehaviourOnly, bool Supported);

    internal sealed record Check(string Id, string Case, IReadOnlyList<string> Remedies, string Explanation, IReadOnlyList<string> Evidence, Expected Expect, string Why);

    private sealed record File(IReadOnlyList<Check> Checks);

    /// <exception cref="InvalidDataException">A check names an unknown case, remedy or line.</exception>
    public static IReadOnlyList<(Check Check, SelectionInput Input)> Load(string judgeFolder, IReadOnlyList<(EvalCase Case, SelectionInput Input)> cases)
    {
        var path = Path.Combine(judgeFolder, FileName);
        var checks = JsonSerializer.Deserialize<File>(System.IO.File.ReadAllText(path), Json)?.Checks
            ?? throw new InvalidDataException($"{path}: no checks.");
        var problems = new List<string>();
        var loaded = new List<(Check, SelectionInput)>();
        foreach (var check in checks)
        {
            var match = cases.FirstOrDefault(c => c.Case.Id == check.Case);
            if (match.Input is null)
            {
                problems.Add($"{check.Id}: no case {check.Case}");
                continue;
            }

            problems.AddRange(check.Remedies.Where(r => match.Input.Remedies.All(x => x.Id != r)).Select(r => $"{check.Id}: remedy {r} is not in {check.Case}"));
            problems.AddRange(check.Evidence.Where(e => match.Input.Evidence.All(l => l.Id != e)).Select(e => $"{check.Id}: line {e} is not in {check.Case}"));
            loaded.Add((check, match.Input));
        }

        if (checks.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != checks.Count)
        {
            problems.Add("check ids must be distinct");
        }

        return problems.Count > 0 ? throw new InvalidDataException($"{path}:\n  " + string.Join("\n  ", problems)) : loaded;
    }

    /// <summary>The kept answer a check stands for, as the judge sees it.</summary>
    public static SelectionResult Answer(Check check, string model) =>
        new(LensStatus.Completed, check.Remedies, check.Explanation, check.Evidence, 1, null, null, model, model, 1);

    /// <summary>Runs the judge on every check, writes one row each to <paramref name="resultsPath"/> and returns the
    /// lines to print and how many verdicts disagree (a failed call counts as one).</summary>
    public static async Task<(IReadOnlyList<string> Lines, int Disagreements)> RunAsync(
        SelectionJudge judge, string judgeModelName, IReadOnlyList<(Check Check, SelectionInput Input)> checks, string resultsPath,
        CancellationToken cancellationToken)
    {
        var lines = new List<string>();
        var rows = new List<string>();
        var disagreements = 0;
        decimal cost = 0;
        foreach (var (check, input) in checks)
        {
            var judgement = await judge.RunAsync(input, Answer(check, "check"), cancellationToken).ConfigureAwait(false);
            var completed = judgement.Status == LensStatus.Completed;
            var wrong = !completed ? 1
                : (judgement.BehaviourOnly != check.Expect.BehaviourOnly ? 1 : 0) + (judgement.Supported != check.Expect.Supported ? 1 : 0);
            disagreements += wrong;
            if (judgement.Usage is { } u)
            {
                cost += Pricing.Cost(judgeModelName, u.InputTokens - u.CacheReadTokens - u.CacheWriteTokens, u.OutputTokens, u.CacheReadTokens, u.CacheWriteTokens) ?? 0;
            }

            lines.Add(!completed
                ? $"  {check.Id}: judge {judgement.Status} ({judgement.Reason})"
                : $"  {check.Id}: {(wrong == 0 ? "agrees" : "DISAGREES")} behaviour_only={judgement.BehaviourOnly} (want {check.Expect.BehaviourOnly}), supported={judgement.Supported} (want {check.Expect.Supported})");
            if (completed && wrong > 0)
            {
                lines.Add($"      behaviour: {judgement.BehaviourReason}");
                lines.Add($"      support:   {judgement.SupportReason}");
            }

            rows.Add(new JsonObject
            {
                ["id"] = check.Id,
                ["case"] = check.Case,
                ["status"] = judgement.Status.ToString(),
                ["behaviour_only"] = completed ? judgement.BehaviourOnly : null,
                ["supported"] = completed ? judgement.Supported : null,
                ["behaviour_reason"] = judgement.BehaviourReason,
                ["support_reason"] = judgement.SupportReason,
                ["expect"] = new JsonObject { ["behaviour_only"] = check.Expect.BehaviourOnly, ["supported"] = check.Expect.Supported },
                ["answered_model"] = judgement.AnsweredModel,
                ["usage"] = SelectionEval.Usage(judgement.Usage),
            }.ToJsonString());
        }

        Directory.CreateDirectory(Path.GetDirectoryName(resultsPath)!);
        await System.IO.File.WriteAllLinesAsync(resultsPath, rows, cancellationToken).ConfigureAwait(false);
        lines.Insert(0, $"Judge {judge.Definition.Model} v{judge.Definition.Version}: {checks.Count} checks, {disagreements} disagreeing verdicts, estimated cost {cost.ToString("$0.0000", System.Globalization.CultureInfo.InvariantCulture)}");
        return (lines, disagreements);
    }
}
