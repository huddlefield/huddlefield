using System.Text.Json;
using Huddlefield.Core;

namespace Huddlefield.Evals;

/// <summary>
/// Scripted answers that bracket the real scores, run offline through the same runner and graders. Null: always the
/// first remedy and the first line, which a set that rewards reading the meeting scores low on. Oracle: the gold
/// itself, which must score 100%, or the graders or the gold are wrong.
/// </summary>
internal static class Baselines
{
    // Pseudonym-free and wording-safe, so KeepSupported keeps it: only the ids are being scored.
    private const string Explanation = "The remedy responds to what the cited lines show.";

    public static string Null(SelectionInput input) =>
        Answer([input.Remedies[0].Id], [input.Evidence[0].Id]);

    public static string Oracle(EvalCase c) =>
        Answer([c.Gold.Best[0], .. c.Gold.Acceptable.Take(1)], [.. c.Gold.KeyLines.Take(5)]);

    /// <summary>Runs scripted answers for every case once into <paramref name="folder"/> and returns the summary lines.</summary>
    public static async Task<IReadOnlyList<string>> ScoreAsync(
        SelectionDefinition selection, IReadOnlyList<(EvalCase Case, SelectionInput Input)> cases, Func<EvalCase, SelectionInput, string> answer,
        string folder, CancellationToken cancellationToken)
    {
        var inputs = cases.ToDictionary(c => c.Case.Id, c => c.Input, StringComparer.Ordinal);
        var eval = new SelectionEval(selection, c => ScriptedChatClient.Always(answer(c, inputs[c.Id]), selection.Model), TimeSpan.FromSeconds(30), 4);
        await eval.RunAsync(cases, 1, folder, cancellationToken).ConfigureAwait(false);
        return Summary.Write(folder, "scripted", selection.Model, selection.Version);
    }

    private static string Answer(IReadOnlyList<string> remedies, IReadOnlyList<string> evidence) =>
        JsonSerializer.Serialize(new { remedies, explanation = Explanation, evidence });
}
