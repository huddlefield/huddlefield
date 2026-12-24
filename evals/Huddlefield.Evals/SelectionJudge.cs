using System.Text.Json;
using Huddlefield.Core;
using Huddlefield.Llm;
using Microsoft.Extensions.AI;

namespace Huddlefield.Evals;

/// <summary>
/// Grades a kept answer's explanation for the two rules code can't check: behaviour only (rule 4 beyond the word list)
/// and supported by the cited lines. One structured call (<see cref="StructuredCall"/>, as production's calls), given the
/// exact selection input and the answer, both as JSON data; the default encoder escapes &lt; and &gt;, so neither can
/// close its block.
/// </summary>
internal sealed class SelectionJudge(JudgeDefinition judge, IChatClient chatClient)
{
    private static readonly JsonSerializerOptions AnswerJson = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public JudgeDefinition Definition => judge;

    public async Task<Judgement> RunAsync(SelectionInput input, SelectionResult kept, CancellationToken cancellationToken)
    {
        var answer = await StructuredCall.RunAsync(chatClient, judge.SystemPrompt, Format(input, kept), judge.Model,
            LensContract.ParseEffort(judge.Effort), judge.Schema, "selection_judgement", "write shorter reasons", cancellationToken).ConfigureAwait(false);
        var completed = answer.Status == LensStatus.Completed;
        bool Verdict(string name) => completed && answer.Result.GetProperty(name).GetBoolean();
        string Text(string name) => completed ? answer.Result.GetProperty(name).GetString()! : "";
        return new Judgement(answer.Status, Verdict(Grader.BehaviourOnly), Text("behaviour_reason"), Verdict(Grader.Supported), Text("support_reason"),
            answer.Attempts, answer.Reason, answer.Usage, judge.Model, answer.AnsweredModel);
    }

    internal static string Format(SelectionInput input, SelectionResult kept) =>
        SelectionRunner.FormatInput(input)
        + "\n<answer>\n"
        + JsonSerializer.Serialize(new { remedies = kept.RemedyIds, explanation = kept.Explanation, evidence = kept.Evidence }, AnswerJson)
        + "\n</answer>";
}
