using System.Text.Json;
using Huddlefield.Core;

namespace Huddlefield.Llm;

/// <summary>What <see cref="StructuredCall"/> got back.</summary>
/// <param name="Status">Completed with a schema-valid <paramref name="Result"/>, Inconclusive or Failed.</param>
/// <param name="Result">The schema-valid answer; default unless completed.</param>
/// <param name="Attempts">Model calls made.</param>
/// <param name="Reason">Why it is inconclusive or failed.</param>
/// <param name="Usage">Tokens used over the attempts that reported usage.</param>
/// <param name="AnsweredModel">The model id the last response named, when it was a plain id.</param>
/// <param name="CanRetry">For a failed call: whether a later run can help.</param>
internal sealed record StructuredAnswer(
    LensStatus Status, JsonElement Result, int Attempts, string? Reason, LensUsage? Usage, string? AnsweredModel, bool CanRetry);
