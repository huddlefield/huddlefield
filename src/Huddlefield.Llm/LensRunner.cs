using System.Globalization;
using System.Text;
using System.Text.Json;
using Huddlefield.Core;
using Microsoft.Extensions.AI;

namespace Huddlefield.Llm;

/// <summary>
/// Runs any lens (ADR 0005) through <see cref="StructuredCall"/>: one structured-output call, schema validation in
/// code, one retry with the specific error, otherwise "inconclusive" (rule 3, ADR 0004).
/// </summary>
/// <remarks>
/// The request holds the lens prompt as a cached system message, and the redacted participants and transcript as the
/// user turn. Evidence and participant checks and re-identification happen afterwards in Core's
/// <see cref="AnalysisPipeline"/>.
/// </remarks>
public sealed class LensRunner(IChatClient chatClient) : ILensRunner
{
    public async Task<LensResult> RunAsync(LensDefinition lens, RedactedSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lens);
        ArgumentNullException.ThrowIfNull(session);
        var schema = LensContract.ParseSchema(lens.OutputSchema);
        var effort = LensContract.ParseEffort(lens.Effort);

        var answer = await StructuredCall.RunAsync(chatClient, lens.SystemPrompt, FormatSession(session), lens.Model, effort, schema,
            "lens_result", "keep rationales short", cancellationToken).ConfigureAwait(false);
        return new LensResult(lens.Id, answer.Status, answer.Status == LensStatus.Completed ? ReadFindings(answer.Result) : [], 0, answer.Attempts,
            answer.Reason, answer.Usage, Model: lens.Model, AnsweredModel: answer.AnsweredModel, CanRetry: answer.CanRetry);
    }

    /// <summary>Text content marked as an Anthropic prompt-cache breakpoint; other providers ignore the mark.</summary>
    internal static TextContent CachedText(string text) => StructuredCall.CachedText(text);

    private static List<LensFinding> ReadFindings(JsonElement result) =>
    [
        .. result.GetProperty("findings").EnumerateArray().Select(f => new LensFinding(
            f.GetProperty("code").GetString()!,
            [.. f.GetProperty("participants").EnumerateArray().Select(e => e.GetString()!)],
            [.. f.GetProperty("evidence").EnumerateArray().Select(e => e.GetString()!)],
            f.GetProperty("rationale").GetString()!,
            Enum.Parse<FindingConfidence>(f.GetProperty("confidence").GetString()!, ignoreCase: true))),
    ];

    // Transcript text is data: it must not close the <transcript> block, open a new tag or start a fake line.
    private static string EscapeForTranscript(string text) => string.Join(' ',
        text.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private static string FormatSession(RedactedSession session)
    {
        var text = new StringBuilder();
        text.Append("<participants>\n");
        foreach (var participant in session.Participants)
        {
            text.Append(CultureInfo.InvariantCulture, $"{participant.Pseudonym}: {participant.Role.ToString().ToLowerInvariant()}\n");
        }

        // A chunk of a long session (M4 Step 7): the utterances just before it stay in the transcript, where prompt.md
        // allows citing ids, but are marked (context) on the line header, which text can't fake (line breaks are
        // removed). The note sits in the user turn, so prompt.md, its cache and the lens version stay the same.
        text.Append("</participants>\n<transcript>\n");
        foreach (var (index, utterance) in session.Utterances.Index())
        {
            text.Append(utterance.Id);
            if (utterance.StartSeconds is { } start)
            {
                var seconds = (int)start;
                text.Append(CultureInfo.InvariantCulture, $" [{seconds / 60:00}:{seconds % 60:00}]");
            }

            text.Append(' ').Append(utterance.Pseudonym);
            if (index < session.ContextUtterances)
            {
                text.Append(" (context)");
            }

            if (utterance.Overlap)
            {
                text.Append(" (overlap)");
            }

            text.Append(": ").Append(EscapeForTranscript(utterance.Text)).Append('\n');
        }

        text.Append("</transcript>");
        if (session.ContextUtterances > 0)
        {
            text.Append('\n').Append(ContextNote);
        }

        return text.ToString();
    }

    internal const string ContextNote =
        "This is one part of a longer meeting. Lines marked (context) come just before it: use them to understand this "
        + "part and cite them as reply targets, but don't code them.";
}
