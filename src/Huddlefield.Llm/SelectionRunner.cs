using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Huddlefield.Core;
using Microsoft.Extensions.AI;

namespace Huddlefield.Llm;

/// <summary>
/// Makes the remedy-selection call (ADR 0012) through <see cref="StructuredCall"/>: the selection prompt as a cached
/// system message, the bounded input as JSON in the user turn. The schema of each call lists the entry's remedy ids and
/// the sent line ids as enums, so a wrong id is retried once with the error (rule 3); pseudonyms and wording are checked
/// afterwards in Core (<see cref="RemedySelection.KeepSupported"/>), which checks the ids again.
/// </summary>
public sealed class SelectionRunner(IChatClient chatClient) : ISelectionRunner
{
    // The default JSON encoder escapes <, > and & as \u003C, \u003E and \u0026, so a line of the meeting can't close
    // the block. Keep it: a relaxed encoder would let "</selection_input>" through.
    private static readonly JsonSerializerOptions InputJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    public async Task<SelectionResult> RunAsync(SelectionDefinition selection, SelectionInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(input);
        var schema = CallSchema(SelectionLoader.ParseSchema(selection.OutputSchema), input);
        var effort = LensContract.ParseEffort(selection.Effort);

        var answer = await StructuredCall.RunAsync(chatClient, selection.SystemPrompt, FormatInput(input), selection.Model, effort, schema,
            "remedy_selection", "write a shorter explanation", cancellationToken).ConfigureAwait(false);
        var completed = answer.Status == LensStatus.Completed;
        return new SelectionResult(
            answer.Status,
            completed ? Strings(answer.Result, "remedies") : [],
            completed ? answer.Result.GetProperty("explanation").GetString()! : "",
            completed ? Strings(answer.Result, "evidence") : [],
            answer.Attempts, answer.Reason, answer.Usage, selection.Model, answer.AnsweredModel, selection.Version);
    }

    // CitableIds is derived from the evidence and is left out.
    internal static string FormatInput(SelectionInput input) =>
        "<selection_input>\n"
        + JsonSerializer.Serialize(new { input.Entry, input.Remedies, input.Subject, input.People, input.Conditions, input.MatchedSessions, input.CurrentValues, input.Evidence }, InputJson)
        + "\n</selection_input>";

    // The configured schema with the ids this call may use as enums.
    internal static JsonElement CallSchema(JsonElement schema, SelectionInput input)
    {
        var node = JsonNode.Parse(schema.GetRawText())!;
        var properties = node["properties"]!;
        properties["remedies"]!["items"]!["enum"] = new JsonArray([.. input.Remedies.Select(r => JsonValue.Create(r.Id))]);
        properties["evidence"]!["items"]!["enum"] = new JsonArray([.. input.Evidence.Select(l => JsonValue.Create(l.Id))]);
        return JsonSerializer.SerializeToElement(node);
    }

    private static List<string> Strings(JsonElement result, string property) =>
        [.. result.GetProperty(property).EnumerateArray().Select(e => e.GetString()!)];
}
