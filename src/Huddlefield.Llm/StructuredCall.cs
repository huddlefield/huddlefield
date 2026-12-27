using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using Huddlefield.Core;
using Microsoft.Extensions.AI;

namespace Huddlefield.Llm;

/// <summary>
/// One structured-output call with schema validation in code, one retry with the specific errors, otherwise
/// inconclusive (rule 3, ADR 0004); API failures after the SDK's retries come back as failed. Shared by the lens and
/// synthesis runners, so the output mode lives in one place.
/// </summary>
/// <remarks>
/// The system prompt is a cached system message, the input the user turn. The full schema goes to the API; the SDK
/// moves constraints the API does not enforce (such as <c>maxLength</c>) into descriptions, and
/// <see cref="JsonSchemaValidator"/> checks all of them here. A retry appends the model's answer and the errors, so
/// earlier turns are never edited.
/// </remarks>
internal static partial class StructuredCall
{
    private const int MaxAttempts = 2;
    private const string CacheCreationKey = "CacheCreationInputTokens";

    // The answering model id comes from the provider, is stored and printed, and keys trends: only a plain id
    // passes, anything else is treated as not named (it is never model prose, Store rules).
    // \z, not $: $ also matches before a final line break.
    [GeneratedRegex(@"^[a-z0-9][a-z0-9.\-]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ModelIdPattern();

    public static async Task<StructuredAnswer> RunAsync(
        IChatClient chatClient, string systemPrompt, string input, string model, ReasoningEffort effort, JsonElement schema,
        string schemaName, string cutOffHint, CancellationToken cancellationToken)
    {
        List<ChatMessage> messages =
        [
            new(ChatRole.System, [CachedText(systemPrompt)]),
            new(ChatRole.User, input),
        ];
        var options = new ChatOptions
        {
            ModelId = model,
            MaxOutputTokens = ChatClientFactory.DefaultMaxOutputTokens,
            Reasoning = new ReasoningOptions { Effort = effort },
            ResponseFormat = ChatResponseFormat.ForJsonSchema(schema, schemaName),
        };

        IReadOnlyList<string> errors = [];
        LensUsage? usage = null;
        string? answeredModel = null;
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            ChatResponse response;
            try
            {
                response = await chatClient.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ApiFailure(ex) is { } failure)
            {
                return new StructuredAnswer(LensStatus.Failed, default, attempt, failure.Reason, usage, answeredModel, failure.CanRetry);
            }

            usage = AddUsage(usage, response.Usage);
            answeredModel = response.ModelId is { } named && ModelIdPattern().IsMatch(named) ? named : answeredModel;
            if (response.FinishReason == ChatFinishReason.ContentFilter)
            {
                return new StructuredAnswer(LensStatus.Inconclusive, default, attempt, "The model declined the request (refusal).", usage, answeredModel, false);
            }

            errors = Check(response, schema, cutOffHint, out var result);
            if (errors.Count == 0)
            {
                return new StructuredAnswer(LensStatus.Completed, result, attempt, null, usage, answeredModel, false);
            }

            messages.AddRange(response.Messages);
            messages.Add(new ChatMessage(ChatRole.User,
                "Your previous answer could not be used:\n- " + string.Join("\n- ", errors) +
                "\nReply again with the complete JSON object."));
        }

        return new StructuredAnswer(LensStatus.Inconclusive, default, MaxAttempts,
            $"No valid answer after {MaxAttempts} attempts: " + string.Join("; ", errors), usage, answeredModel, false);
    }

    /// <summary>Text content marked as an Anthropic prompt-cache breakpoint; other providers ignore the mark.</summary>
    public static TextContent CachedText(string text) => new TextContent(text).WithCacheControl(new CacheControlEphemeral());

    // The call failed after the SDK's own retries (the caller checks it wasn't cancelled: that stops the run). The
    // reason names the status only: an error body can quote the request, so it is never shown or kept. Statuses the
    // SDK retries can pass on a later run; the others need a fix first.
    internal static (string Reason, bool CanRetry)? ApiFailure(Exception ex) => ex switch
    {
        AnthropicApiException api when Describe(api.StatusCode) is var (label, canRetry) => (
            string.Create(CultureInfo.InvariantCulture, $"The API call failed with HTTP {(int)api.StatusCode}{label}{(canRetry ? " after retrying" : "")}."),
            canRetry),
        AnthropicIOException => ("The API could not be reached after retrying.", true),
        TaskCanceledException { InnerException: TimeoutException } => ("The API call timed out after retrying.", true),
        AnthropicException => ("The API's answer could not be read.", false),
        _ => null,
    };

    internal static bool IsKeyRejected(Exception ex) => ex is AnthropicApiException { StatusCode: HttpStatusCode.Unauthorized };

    private static (string Label, bool CanRetry) Describe(HttpStatusCode status) => (int)status switch
    {
        401 => (" (API key rejected: check HUDDLEFIELD_ANTHROPIC_API_KEY)", false),
        403 => (" (not allowed for this API key)", false),
        404 => (" (model not found: check lenses/models.json)", false),
        413 => (" (request too large)", false),
        408 => (" (request timeout)", true),
        409 => (" (conflict)", true),
        429 => (" (rate limited)", true),
        529 => (" (overloaded)", true),
        >= 500 => (" (server error)", true),
        _ => ("", false),
    };

    private static IReadOnlyList<string> Check(ChatResponse response, JsonElement schema, string cutOffHint, out JsonElement result)
    {
        result = default;
        if (response.FinishReason == ChatFinishReason.Length)
        {
            return [$"The answer was cut off at the output token limit; {cutOffHint}."];
        }

        try
        {
            using var document = JsonDocument.Parse(response.Text);
            result = document.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            return [$"The answer is not valid JSON: {ex.Message}"];
        }

        return JsonSchemaValidator.Validate(schema, result);
    }

    // The Anthropic IChatClient puts cache reads in CachedInputTokenCount and cache writes in AdditionalCounts;
    // InputTokenCount already includes both. Other providers may report only input and output.
    internal static LensUsage? UsageOf(UsageDetails? usage)
    {
        if (usage is null)
        {
            return null;
        }

        long cacheWrite = 0;
        usage.AdditionalCounts?.TryGetValue(CacheCreationKey, out cacheWrite);
        return new LensUsage(
            usage.InputTokenCount ?? 0,
            usage.CachedInputTokenCount ?? 0,
            cacheWrite,
            usage.OutputTokenCount ?? 0);
    }

    private static LensUsage? AddUsage(LensUsage? total, UsageDetails? usage) =>
        UsageOf(usage) is not { } call ? total : total is null ? call : total.Add(call);
}
