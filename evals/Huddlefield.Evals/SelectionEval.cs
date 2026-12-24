using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Huddlefield.Core;
using Huddlefield.Llm;
using Microsoft.Extensions.AI;

namespace Huddlefield.Evals;

/// <summary>
/// Runs the remedy-selection flow as production does (<see cref="SelectionRunner"/>, then
/// <see cref="RemedySelection.KeepSupported"/>) over every case and rep, and writes what the report builder reads into
/// one variant folder: <c>results.jsonl</c> (a row as each case completes), <c>traces/&lt;id&gt;_rep&lt;k&gt;.json</c> and
/// <c>errors.jsonl</c>. A rep already in <c>results.jsonl</c> is skipped, so a stopped run resumes; one folder holds one
/// model and selection version. A call that fails, times out or is answered by another model is appended to
/// <c>errors.jsonl</c> (every failed attempt stays, for its cost) and is never scored 0; it runs again next time.
/// With a judge, every kept answer is also judged; a judge call that fails sends the whole rep to errors, so a scored
/// row always has both the code and the judge metrics.
/// </summary>
internal sealed class SelectionEval(
    SelectionDefinition selection, Func<EvalCase, IChatClient> clientFor, TimeSpan timeout, int concurrency, SelectionJudge? judge = null)
{
    public const string ResultsFile = "results.jsonl";
    public const string ErrorsFile = "errors.jsonl";
    public const string TracesFolder = "traces";

    private static readonly JsonSerializerOptions Row = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private static readonly JsonSerializerOptions Trace = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, WriteIndented = true };

    /// <summary>Runs the reps not yet in <paramref name="folder"/>; returns how many ran and how many went to errors.</summary>
    public async Task<(int Ran, int Errors)> RunAsync(
        IReadOnlyList<(EvalCase Case, SelectionInput Input)> cases, int reps, string folder, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.Combine(folder, TracesFolder));
        var results = Path.Combine(folder, ResultsFile);
        if (ResultRows(results).FirstOrDefault(r => Setup(r["meta"]) != Setup()) is { } other)
        {
            throw new InvalidOperationException($"{folder} holds runs of {Setup(other["meta"])}, not {Setup()}: use a new --variant.");
        }

        var done = Done(results);
        if (!EndsWithNewline(results))
        {
            // A run stopped mid-write: start the next row on its own line.
            await File.AppendAllTextAsync(results, "\n", cancellationToken).ConfigureAwait(false);
        }

        // Errors are kept across runs: each failed call was paid for, and Summary counts its tokens.
        var errors = Path.Combine(folder, ErrorsFile);
        if (!EndsWithNewline(errors))
        {
            await File.AppendAllTextAsync(errors, "\n", cancellationToken).ConfigureAwait(false);
        }

        var work = cases.SelectMany(c => Enumerable.Range(1, reps).Select(rep => (c.Case, c.Input, Rep: rep)))
            .Where(w => !done.Contains((w.Case.Id, w.Rep)))
            .ToList();
        using var gate = new SemaphoreSlim(concurrency);
        using var write = new SemaphoreSlim(1, 1);
        var failed = 0;
        await Task.WhenAll(work.Select(async w =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (await RunOneAsync(w.Case, w.Input, w.Rep, folder, write, cancellationToken).ConfigureAwait(false) is { } error)
                {
                    Interlocked.Increment(ref failed);
                    await AppendAsync(errors, error, write, cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                gate.Release();
            }
        })).ConfigureAwait(false);
        return (work.Count, failed);
    }

    // What a folder's rows must share: the flow under test and the judge that graded it.
    private string Setup() =>
        $"{selection.Model} v{selection.Version}, judge {(judge is null ? "none" : $"{judge.Definition.Model} v{judge.Definition.Version}")}";

    private static string Setup(JsonNode? meta) =>
        $"{meta?["requested_model"]} v{meta?["selection_version"]}, judge {(meta?["judge_model"] is { } model ? $"{model} v{meta["judge_version"]}" : "none")}";

    // Writes the row and trace of a scored rep; returns the error row of one that can't be scored.
    private async Task<JsonObject?> RunOneAsync(
        EvalCase c, SelectionInput input, int rep, string folder, SemaphoreSlim write, CancellationToken cancellationToken)
    {
        using var ceiling = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ceiling.CancelAfter(timeout);
        var clock = Stopwatch.StartNew();
        SelectionResult result;
        try
        {
            result = await new SelectionRunner(clientFor(c)).RunAsync(selection, input, ceiling.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The runner returns no usage for a cancelled call, so a timeout's tokens are unknown (Summary counts these).
            return Error(c, rep, "timeout", $"No answer within {timeout.TotalSeconds:0} s.", null, 0);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is not OperationCanceledException)
        {
            // The type only: an error message can quote the request.
            return Error(c, rep, "exception", $"The call threw {ex.GetType().Name}.", null, 0);
        }

        var latency = clock.Elapsed.TotalSeconds;
        if (result.Status == LensStatus.Failed)
        {
            return Error(c, rep, "api", result.Reason ?? "The API call failed.", result, result.Attempts);
        }

        if (!Served(result.Model, result.AnsweredModel))
        {
            return Error(c, rep, "served_model_mismatch", $"Asked for {result.Model}, answered by {result.AnsweredModel ?? "an unnamed model"}.", result, result.Attempts);
        }

        var kept = RemedySelection.KeepSupported(result, input);
        Judgement? judgement = null;
        if (judge is not null && kept.Status == LensStatus.Completed)
        {
            using var judgeCeiling = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            judgeCeiling.CancelAfter(timeout);
            try
            {
                judgement = await judge.RunAsync(input, kept, judgeCeiling.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return Error(c, rep, "judge_timeout", $"The judge gave no answer within {timeout.TotalSeconds:0} s.", result, result.Attempts);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is not OperationCanceledException)
            {
                return Error(c, rep, "judge_exception", $"The judge call threw {ex.GetType().Name}.", result, result.Attempts);
            }

            if (judgement.Status != LensStatus.Completed)
            {
                var failure = judgement.Status == LensStatus.Failed ? "judge_api" : "judge_inconclusive";
                return Error(c, rep, failure, judgement.Reason ?? "The judge gave no verdict.", result, result.Attempts, judgement);
            }

            if (!Served(judgement.Model, judgement.AnsweredModel))
            {
                return Error(c, rep, "judge_served_model_mismatch",
                    $"Asked the judge for {judgement.Model}, answered by {judgement.AnsweredModel ?? "an unnamed model"}.", result, result.Attempts, judgement);
            }
        }

        // The exact text the model got: cases are synthetic and pseudonymized (rule 2), and the folder is gitignored.
        var prompt = SelectionRunner.FormatInput(input);
        var row = new JsonObject
        {
            ["prompt_id"] = c.Id,
            ["rep"] = rep,
            ["prompt"] = prompt,
            ["tags"] = new JsonArray([c.EntryId, .. c.Tags.Select(t => (JsonNode?)t)]),
            ["status"] = result.Reason?.Contains("cut off", StringComparison.Ordinal) == true ? "truncated" : "ok",
            ["grade"] = new JsonObject([.. Grader.Grade(c, input, kept, judgement).Select(g => KeyValuePair.Create(g.Key, (JsonNode?)g.Value))]),
            ["model"] = result.AnsweredModel,
            ["usage"] = Usage(result.Usage),
            ["judge_usage"] = Usage(judgement?.Usage),
            ["latency_s"] = Math.Round(latency, 2),
            ["meta"] = new JsonObject
            {
                ["entry"] = c.EntryId,
                ["status"] = JsonNamingPolicy.SnakeCaseLower.ConvertName(kept.Status.ToString()),
                ["remedies"] = new JsonArray([.. kept.RemedyIds.Select(id => (JsonNode?)id)]),
                ["evidence"] = new JsonArray([.. kept.Evidence.Select(id => (JsonNode?)id)]),
                ["attempts"] = result.Attempts,
                ["reason"] = kept.Reason,
                ["requested_model"] = result.Model,
                ["selection_version"] = result.Version,
                ["judge_model"] = judge?.Definition.Model,
                ["judge_version"] = judge?.Definition.Version,
                ["judge"] = judgement is null ? null : new JsonObject
                {
                    ["behaviour_reason"] = judgement.BehaviourReason,
                    ["support_reason"] = judgement.SupportReason,
                    ["attempts"] = judgement.Attempts,
                    ["answered_model"] = judgement.AnsweredModel,
                },
            },
        };

        var answer = kept.Status == LensStatus.Completed
            ? JsonSerializer.Serialize(new { remedies = kept.RemedyIds, explanation = kept.Explanation, evidence = kept.Evidence }, Trace)
            : $"({kept.Reason})";
        var trace = new[]
        {
            new { Role = "system", Content = selection.SystemPrompt },
            new { Role = "user", Content = prompt },
            new { Role = "assistant", Content = answer },
        }.ToList();
        if (judgement is not null)
        {
            // The judge's reasons as a last turn, so the trace shows why each judge metric scored as it did.
            trace.Add(new
            {
                Role = "judge",
                Content = $"behaviour_only={judgement.BehaviourOnly}: {judgement.BehaviourReason}\nsupported={judgement.Supported}: {judgement.SupportReason}",
            });
        }

        await File.WriteAllTextAsync(Path.Combine(folder, TracesFolder, $"{c.Id}_rep{rep}.json"), JsonSerializer.Serialize(trace, Trace), cancellationToken)
            .ConfigureAwait(false);
        await AppendAsync(Path.Combine(folder, ResultsFile), row, write, cancellationToken).ConfigureAwait(false);
        return null;
    }

    // The provider may name a dated snapshot of the requested id (claude-x-1 answered as claude-x-1-20260101).
    private static bool Served(string model, string? answeredModel) =>
        answeredModel is { } answered
        && (answered == model || answered.StartsWith(model + "-", StringComparison.Ordinal));

    private static JsonObject Error(
        EvalCase c, int rep, string failureClass, string reason, SelectionResult? result, int attempts, Judgement? judgement = null) => new()
        {
            ["prompt_id"] = c.Id,
            ["rep"] = rep,
            ["failure_class"] = failureClass,
            ["reason"] = reason,
            ["model"] = result?.AnsweredModel,
            ["usage"] = Usage(result?.Usage),
            ["judge_usage"] = Usage(judgement?.Usage),
            ["attempts"] = attempts,
        };

    // The API's split: input_tokens excludes what was read from or written to the cache.
    internal static JsonObject? Usage(LensUsage? usage) => usage is null ? null : new JsonObject
    {
        ["input_tokens"] = usage.InputTokens - usage.CacheReadTokens - usage.CacheWriteTokens,
        ["output_tokens"] = usage.OutputTokens,
        ["cache_read_input_tokens"] = usage.CacheReadTokens,
        ["cache_creation_input_tokens"] = usage.CacheWriteTokens,
    };

    /// <summary>The (case, rep) keys already scored in a results file.</summary>
    internal static HashSet<(string Id, int Rep)> Done(string results) =>
        [.. ResultRows(results).Select(r => (r["prompt_id"]!.GetValue<string>(), r["rep"]!.GetValue<int>()))];

    /// <summary>The rows of a results or errors file, none when it doesn't exist; a half-written line (a run stopped
    /// mid-write) is skipped.</summary>
    internal static IEnumerable<JsonObject> ResultRows(string results)
    {
        if (!File.Exists(results))
        {
            yield break;
        }

        foreach (var line in File.ReadLines(results).Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            JsonObject? row;
            try
            {
                row = JsonNode.Parse(line) as JsonObject;
            }
            catch (JsonException)
            {
                continue;
            }

            if (row is not null)
            {
                yield return row;
            }
        }
    }

    private static bool EndsWithNewline(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length == 0)
        {
            return true;
        }

        using var file = File.OpenRead(path);
        file.Seek(-1, SeekOrigin.End);
        return file.ReadByte() == '\n';
    }

    private static async Task AppendAsync(string path, JsonObject row, SemaphoreSlim write, CancellationToken cancellationToken)
    {
        var line = row.ToJsonString(Row) + "\n";
        await write.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await File.AppendAllTextAsync(path, line, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            write.Release();
        }
    }
}
