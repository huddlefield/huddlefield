using System.Text;
using Anthropic.Models.Messages;
using Huddlefield.Core;
using Microsoft.Extensions.AI;

namespace Huddlefield.Llm;

/// <summary>
/// Answers one open question about stored meetings (ADR 0019): a researcher that may call only the tools it is given, then
/// a writer with no tools that sees the question and the researcher's summary. Code fixes the order and the limits:
/// <see cref="MaxRounds"/> research calls and <see cref="MaxCostUsd"/> for the whole question.
/// </summary>
/// <remarks>
/// Rules 1 and 3 have a stated exception here: the researcher picks its lookups and the answer is free text, so nothing
/// it writes is stored. The question must hold pseudonyms already (rule 2); the caller turns names into them.
/// </remarks>
/// <param name="chatClient">Must not hand a declined call to another model (<see cref="ChatClientFactory.CreateWithoutFallback()"/>):
/// that is billed at the other model's price, which the cap can't see.</param>
public sealed class QuestionRunner(IChatClient chatClient)
{
    public const int MaxRounds = 12;

    public const decimal MaxCostUsd = 1.00m;

    /// <summary>For each call, thinking included. Lower than a lens call's: it is part of what each call could cost.</summary>
    internal const int MaxOutputTokens = 8000;

    // What the API adds to the text we send: the tool-use system prompt (under 300 tokens) and the framing of messages
    // and results. Generous, since it is only used for the most a call could cost.
    private const int OverheadTokens = 1000;

    // What one round of lookups usually stays under; only used to see whether another round still fits the cap.
    private const int LookupTokens = 10_000;

    internal const string OtherToolMessage = "Only the Huddlefield session tools are available to this assistant.";

    internal const string BadArgumentsMessage = "The tool's arguments were not valid JSON.";

    /// <param name="question">The coded question, with the earlier coded exchanges when it is a follow-up.</param>
    /// <param name="today">The coach's date, for questions such as "how was last month?".</param>
    /// <param name="tools">The only tools the researcher may call.</param>
    /// <returns>The answer, or why there is none; also when <paramref name="cancellationToken"/> stops it, so that what it
    /// cost isn't lost.</returns>
    public async Task<QuestionAnswer> AskAsync(
        string question, DateOnly today, IReadOnlyList<AIFunction> tools, ModelEntry model, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(model);
        if (!ModelPrices.Knows(model.Name))
        {
            return new QuestionAnswer(null, $"There is no price for the model '{model.Name}', so its cost can't be limited.", 0m);
        }

        var spending = new Spending(model.Name);
        var input = QuestionPrompts.WithDate(question, today);
        try
        {
            var (summary, summaryTokens) = await ResearchAsync(input, tools, model, spending, cancellationToken).ConfigureAwait(false);
            var writer = new Exchange(QuestionPrompts.Writer, QuestionPrompts.ForWriter(input, summary), [], WriterInputTokens(input, summaryTokens));
            var draft = await CallAsync(writer, model, mayUseTools: false, reserve: 0m, spending, cancellationToken).ConfigureAwait(false);
            return new QuestionAnswer(TextOf(draft), null, spending.Total);
        }
        catch (StoppedException stopped)
        {
            return new QuestionAnswer(null, stopped.Message, spending.Total, stopped.KeyRejected);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // Not only OperationCanceledException: stopping can also show up as a broken connection.
            return new QuestionAnswer(null, "Stopped.", spending.Total);
        }
    }

    private async Task<(string Summary, long Tokens)> ResearchAsync(
        string input, IReadOnlyList<AIFunction> tools, ModelEntry model, Spending spending, CancellationToken cancellationToken)
    {
        // Kept back throughout, so paid research is never left without an answer.
        var writer = spending.Most(WriterInputTokens(input, MaxOutputTokens));
        var exchange = new Exchange(QuestionPrompts.Researcher, input, tools, OverheadTokens + MostTokens(QuestionPrompts.Researcher) + MostTokens(input)
            + tools.Sum(t => MostTokens(t.Name) + MostTokens(t.Description) + MostTokens(t.JsonSchema.GetRawText())));
        for (var round = 1; ; round++)
        {
            // After lookups there must be room for one more call, which reads them.
            var next = spending.Most(exchange.MostInputTokens + MaxOutputTokens + LookupTokens);
            var last = round == MaxRounds || spending.Total + spending.Most(exchange.MostInputTokens) + next + writer > MaxCostUsd;
            if (last)
            {
                exchange.AddNote(QuestionPrompts.NoMoreLookups);
            }

            var response = await CallAsync(exchange, model, mayUseTools: !last, writer, spending, cancellationToken).ConfigureAwait(false);
            var calls = response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().ToList();
            if (calls.Count == 0)
            {
                return (TextOf(response), StructuredCall.UsageOf(response.Usage)?.OutputTokens ?? MaxOutputTokens);
            }

            if (last)
            {
                throw new StoppedException("The question needed more lookups than one question may make. Ask something narrower.");
            }

            var results = new List<(FunctionCallContent Call, string Text)>();
            foreach (var call in calls)
            {
                results.Add((call, await LookUpAsync(call, tools, cancellationToken).ConfigureAwait(false)));
            }

            exchange.Add(response, results);
        }
    }

    // The summary was the researcher's output, so its size in tokens is known.
    private static long WriterInputTokens(string input, long summaryTokens) =>
        OverheadTokens + MostTokens(QuestionPrompts.Writer) + MostTokens(input) + summaryTokens;

    // A token is never less than one byte, so this can't be too low (it is usually about four times too high).
    private static long MostTokens(string text) => Encoding.UTF8.GetByteCount(text);

    // The allowlist in code: only a tool the caller passed runs, whatever the model asks for (exact, case-sensitive).
    private static async Task<string> LookUpAsync(FunctionCallContent call, IReadOnlyList<AIFunction> tools, CancellationToken cancellationToken)
    {
        if (tools.FirstOrDefault(t => string.Equals(t.Name, call.Name, StringComparison.Ordinal)) is not { } tool)
        {
            return OtherToolMessage;
        }

        if (call.Exception is not null)
        {
            return BadArgumentsMessage;
        }

        try
        {
            // Wrong arguments and consent refusals come back as results; an exception means the tools can't be reached.
            var result = await tool.InvokeAsync(new AIFunctionArguments(call.Arguments), cancellationToken).ConfigureAwait(false);
            return result?.ToString() ?? "";
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new StoppedException("The stored meetings could not be read.", ex);
        }
    }

    private async Task<ChatResponse> CallAsync(
        Exchange exchange, ModelEntry model, bool mayUseTools, decimal reserve, Spending spending, CancellationToken cancellationToken)
    {
        var most = spending.Most(exchange.MostInputTokens);
        if (spending.Total + most + reserve > MaxCostUsd)
        {
            throw new StoppedException(FormattableString.Invariant(
                $"Stopped before the next call: it could have taken this question past ${MaxCostUsd:0.00}. Ask something narrower."));
        }

        var options = new ChatOptions
        {
            ModelId = model.Id,
            MaxOutputTokens = MaxOutputTokens,
            Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Medium },
        };
        if (exchange.Tools.Count > 0)
        {
            // The last round keeps the tools (the conversation refers to them) but may not call them.
            options.Tools = [.. exchange.Tools];
            options.ToolMode = mayUseTools ? ChatToolMode.Auto : ChatToolMode.None;
        }

        ChatResponse response;
        try
        {
            response = await chatClient.GetResponseAsync(exchange.Messages, options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && StructuredCall.ApiFailure(ex) is { } failure)
        {
            throw new StoppedException(failure.Reason, ex) { KeyRejected = StructuredCall.IsKeyRejected(ex) };
        }

        var usage = StructuredCall.UsageOf(response.Usage);
        spending.Add(usage, most);
        exchange.Used(usage);
        if (response.FinishReason == ChatFinishReason.ContentFilter)
        {
            throw new StoppedException("Claude declined to answer this question.");
        }

        // Cut off, a tool call may be incomplete and a text would silently miss its end.
        return response.FinishReason == ChatFinishReason.Length
            ? throw new StoppedException("The answer was too long and got cut off. Ask something narrower.")
            : response;
    }

    private static string TextOf(ChatResponse response) =>
        string.IsNullOrWhiteSpace(response.Text) ? throw new StoppedException("Claude returned no answer.") : response.Text.Trim();

    /// <summary>One model's conversation, and the most input tokens its next call can hold.</summary>
    private sealed class Exchange
    {
        private FunctionResultContent? _cached;

        public Exchange(string systemPrompt, string input, IReadOnlyList<AIFunction> tools, long mostInputTokens)
        {
            Tools = tools;
            Messages = [new(ChatRole.System, [StructuredCall.CachedText(systemPrompt)]), new(ChatRole.User, input)];
            MostInputTokens = mostInputTokens;
        }

        public IReadOnlyList<AIFunction> Tools { get; }

        public List<ChatMessage> Messages { get; }

        public long MostInputTokens { get; private set; }

        // The next call repeats this one's input and output, so their real counts replace the estimate.
        public void Used(LensUsage? usage) =>
            MostInputTokens = usage is null ? MostInputTokens + MaxOutputTokens : usage.InputTokens + usage.OutputTokens;

        public void Add(ChatResponse response, List<(FunctionCallContent Call, string Text)> results)
        {
            Messages.AddRange(response.Messages);
            var contents = results.Select(r => new FunctionResultContent(r.Call.CallId, r.Text)).ToList();

            // One cache breakpoint moves along with the conversation; the API allows only four.
            _cached?.WithCacheControl((CacheControlEphemeral?)null);
            _cached = contents[^1].WithCacheControl(new CacheControlEphemeral());
            Messages.Add(new ChatMessage(ChatRole.Tool, [.. contents]));
            MostInputTokens += OverheadTokens + results.Sum(r => MostTokens(r.Text));
        }

        public void AddNote(string note)
        {
            Messages.Add(new ChatMessage(ChatRole.User, note));
            MostInputTokens += MostTokens(note);
        }
    }

    private sealed class Spending(string modelName)
    {
        public decimal Total { get; private set; }

        // Everything written to the cache, the dearest kind of input, and an answer up to the limit.
        public decimal Most(long inputTokens) =>
            ModelPrices.CallCost(modelName, new LensUsage(inputTokens, 0, inputTokens, MaxOutputTokens))!.Value;

        // An answer without usage counts as the most it could have cost.
        public void Add(LensUsage? usage, decimal most) =>
            Total += usage is null ? most : ModelPrices.CallCost(modelName, usage)!.Value;
    }

#pragma warning disable CA1032, CA1064 // Private: it only carries a fixed text from the loop to AskAsync.
    private sealed class StoppedException(string message, Exception? innerException = null) : Exception(message, innerException)
#pragma warning restore CA1032, CA1064
    {
        public bool KeyRejected { get; init; }
    }
}
