using System.Text.Json;
using System.Text.Json.Serialization;
using Huddlefield.Core;
using Microsoft.Extensions.AI;

namespace Huddlefield.Llm;

/// <summary>
/// Makes the synthesis call (ADR 0010) through <see cref="StructuredCall"/>: the synthesis prompt as a cached system
/// message, the bounded input as JSON in the user turn. Evidence, people, patterns and wording are checked afterwards
/// in Core (<see cref="Synthesis.KeepSupported"/>).
/// </summary>
public sealed class SynthesisRunner(IChatClient chatClient) : ISynthesisRunner
{
    // The JSON writer escapes <, > and & as \u003C, \u003E and \u0026, so rationale text can't close the block.
    private static readonly JsonSerializerOptions InputJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    public async Task<SynthesisResult> RunAsync(SynthesisDefinition synthesis, SynthesisInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(synthesis);
        ArgumentNullException.ThrowIfNull(input);
        var schema = SynthesisLoader.ParseSchema(synthesis.OutputSchema);
        var effort = LensContract.ParseEffort(synthesis.Effort);

        var answer = await StructuredCall.RunAsync(chatClient, synthesis.SystemPrompt, FormatInput(input), synthesis.Model, effort, schema,
            "synthesis_result", "write fewer, shorter observations", cancellationToken).ConfigureAwait(false);
        return new SynthesisResult(answer.Status, answer.Status == LensStatus.Completed ? ReadObservations(answer.Result) : [], 0, answer.Attempts,
            answer.Reason, answer.Usage, synthesis.Model, answer.AnsweredModel, synthesis.Version);
    }

    internal static string FormatInput(SynthesisInput input) =>
        "<lens_results>\n" + JsonSerializer.Serialize(new { input.People, input.Lenses, input.NotCompleted }, InputJson) + "\n</lens_results>";

    private static List<SynthesisObservation> ReadObservations(JsonElement result) =>
    [
        .. result.GetProperty("observations").EnumerateArray().Select(o => new SynthesisObservation(
            o.GetProperty("text").GetString()!,
            [.. o.GetProperty("participants").EnumerateArray().Select(e => e.GetString()!)],
            [.. o.GetProperty("evidence").EnumerateArray().Select(e => e.GetString()!)],
            o.GetProperty("pattern").GetString() is { Length: > 0 } pattern ? pattern : null)),
    ];
}
