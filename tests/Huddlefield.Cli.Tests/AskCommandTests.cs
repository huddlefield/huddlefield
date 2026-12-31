using System.Net;
using Huddlefield.Llm;
using Huddlefield.Llm.Tests;
using Microsoft.Extensions.AI;

namespace Huddlefield.Cli.Tests;

/// <summary>
/// <c>huddlefield ask</c> on a real store and the real server in process; only Claude is invented.
/// </summary>
public sealed class AskCommandTests : IAsyncLifetime
{
    private const string Team = "Alpha";
    private static readonly string LensesRoot = Path.Combine(AppContext.BaseDirectory, "lenses");
    private readonly TempFolder _temp = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => new(ConsentedStore.CreateAsync(_temp.DatabasePath, Team, ["Dana Lee", "Sam Ortiz"], Token));

    public ValueTask DisposeAsync()
    {
        _temp.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task<(int Exit, string Output, string Error, Claude Claude)> AskAsync(
        string? question, string[]? typed = null, string[]? answers = null, bool codes = false, bool yes = false, bool checkOnly = false,
        bool terminal = true, string team = Team, string model = "sonnet", Func<int, Task>? beforeLine = null)
    {
        using var output = new StringWriter { NewLine = "\n" };
        using var error = new StringWriter { NewLine = "\n" };
        var claude = new Claude(answers ?? []);
        using var input = new Coach(typed ?? [], beforeLine);
        var exit = await AskCommand.RunAsync(
            new AskRequest(question, team, _temp.DatabasePath, model, codes, yes, checkOnly), LensesRoot, () => new QuestionRunner(claude),
            terminal ? new AskTerminal(input, input.DiscardTyped) : null, output, error, Token);
        return (exit, output.ToString(), error.ToString(), claude);
    }

    private Task WithdrawAsync(string person) => RunAsync((o, e) => ConsentCommand.WithdrawAsync(Team, person, null, "2026-11-01", _temp.DatabasePath, o, e, Token));

    private void HideStore()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Move(_temp.DatabasePath, _temp.DatabasePath + ".away");
    }

    private static async Task RunAsync(Func<TextWriter, TextWriter, Task<int>> command)
    {
        var run = await PeopleCommandTests.RunAsync(command);
        Assert.True(run.ExitCode == 0, run.Error);
    }

    [Fact]
    public async Task AFollowUp_CarriesTheCodedConversation_AndNoNameIsEverSent()
    {
        var (exit, output, error, claude) = await AskAsync(
            "Did Dana or Sam Ortiz speak most?", ["", "How did Dana's share change?", "", ""], ["P1 spoke most.", "P1 went up, anon-1 down."]);

        Assert.Equal(0, exit);
        Assert.Equal("Dana Lee spoke most.\nDana Lee went up, anon-1 down.\n", output);
        Assert.Contains("Will send: Did P1 or P2 speak most?", error, StringComparison.Ordinal);
        Assert.Contains("Will send (with the last 1 coded question and answer): How did P1's share change?", error, StringComparison.Ordinal);
        Assert.Contains("total so far: $", error, StringComparison.Ordinal);
        Assert.Contains("Coach: Did P1 or P2 speak most?\n\nYou: P1 spoke most.", claude.Questions[1], StringComparison.Ordinal);
        Assert.EndsWith("The coach's question now: How did P1's share change?", claude.Questions[1], StringComparison.Ordinal);
        Assert.All(new[] { "dana", "lee", "ortiz", Team }, name => Assert.DoesNotContain(name, claude.Everything, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task TheResearcher_GetsTheFourToolsAndTheirRealResults()
    {
        var (_, _, _, claude) = await AskAsync("How many meetings?", ["", ""], ["None."]);

        Assert.Equal(["compare_sessions", "get_findings", "get_session_metrics", "list_sessions"], claude.Tools);
        Assert.StartsWith("{", claude.LookupResult, StringComparison.Ordinal);
        Assert.Contains("\"total\":0", claude.LookupResult, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PeopleOnAnEarlierForm_AreNamedBeforeAnythingIsSent()
    {
        // Form v4 is the first that describes ask (ADR 0020); Claude apps still accept v2.
        await ConsentedStore.AddAsync(_temp.DatabasePath, Team, "Priya Nair", Token, template: "v3");

        var (exit, _, error, claude) = await AskAsync(null, checkOnly: true);

        Assert.Equal(0, exit);
        Assert.Contains("Note: withheld from ask: the speaking numbers of any meeting with P3 (Priya Nair), and lens results that name them.", error, StringComparison.Ordinal);
        Assert.DoesNotContain("Dana Lee", error, StringComparison.Ordinal);
        Assert.Empty(claude.Questions);
    }

    [Fact]
    public async Task SomeoneWhoWithdrew_IsNotListedAsMissingConsent()
    {
        await WithdrawAsync("P2");

        var (_, _, error, _) = await AskAsync(null, checkOnly: true);

        Assert.Contains("for good: the speaking numbers of earlier meetings with P2 (Sam Ortiz), who withdrew.", error, StringComparison.Ordinal);
        Assert.DoesNotContain("It needs their group consent", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SomeoneMovedToAnEarlierFormBetweenQuestions_IsNamedBeforeTheNextOneIsSent()
    {
        // Lines: Enter, the follow-up (consent changed just before), n, end.
        var (_, _, error, claude) = await AskAsync(
            "How was Dana?", ["", "And Sam?", "n", ""], ["P1 led."],
            beforeLine: line => line == 1
                ? RunAsync((o, e) => ConsentCommand.VerbalAsync(
                    Team, "P2", "group", "Yes.", "2026-11-01", "v3", ConsentCommandTests.TemplatesRoot, _temp.DatabasePath, o, e, Token))
                : Task.CompletedTask);

        Assert.Single(claude.Questions);
        var note = error.IndexOf("any meeting with P2 (Sam Ortiz)", StringComparison.Ordinal);
        Assert.InRange(note, 0, error.IndexOf("Will send: And P2?", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Codes_LeavesTheCodesInTheAnswer()
    {
        var (_, output, _, claude) = await AskAsync("Did Dana talk?", ["", ""], ["P1 did."], codes: true);

        Assert.Equal("P1 did.\n", output);
        Assert.Equal("Did P1 talk?", claude.Questions[0]);
    }

    [Theory]
    [InlineData("n")]
    [InlineData("what?")]
    [InlineData(null)]
    public async Task AnythingButEnterOrYes_SendsNothing(string? reply)
    {
        var (exit, output, error, claude) = await AskAsync("Did Danna talk?", reply is null ? [] : [reply, ""]);

        Assert.Equal((0, ""), (exit, output));
        Assert.Empty(claude.Questions);
        Assert.Contains("Not sent.", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAmbiguousName_IsNotSentAndCanBeAskedAgain()
    {
        await ConsentedStore.AddAsync(_temp.DatabasePath, Team, "Dana Park", Token);

        var (_, _, error, claude) = await AskAsync("How was Dana?", ["How was Dana Park?", "", ""], ["Fine."]);

        Assert.Contains("\"Dana\" can mean Dana Lee (P1), Dana Park (P3)", error, StringComparison.Ordinal);
        Assert.Equal(["How was P3?"], claude.Questions);
    }

    [Fact]
    public async Task ConsentWithdrawnWhileWaitingForEnter_ForgetsTheConversationAndAsksAgain()
    {
        // Lines: Enter, the follow-up, Enter (withdrawn just before), Enter again, end.
        var (_, _, error, claude) = await AskAsync(
            "How was Dana?", ["", "And Sam?", "", "", ""], ["P1 led.", "P2 followed."], beforeLine: line => line == 2 ? WithdrawAsync("P1") : Task.CompletedTask);

        Assert.Equal(["How was P1?", "And P2?"], claude.Questions);
        Assert.Contains("are forgotten", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ANameAddedWhileWaitingForEnter_IsCodedBeforeAnythingIsSent()
    {
        var (_, _, error, claude) = await AskAsync(
            "How was Priya Nair?", ["", "", ""], ["Fine."],
            beforeLine: line => line == 0 ? ConsentedStore.AddAsync(_temp.DatabasePath, Team, "Priya Nair", Token) : Task.CompletedTask);

        Assert.Equal(["How was P3?"], claude.Questions);
        Assert.Contains("please look again", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NamesThatCannotBeRead_SendNothing()
    {
        var (_, _, error, claude) = await AskAsync(
            "How was Dana?", ["", ""], beforeLine: line =>
            {
                if (line == 0)
                {
                    HideStore();
                }

                return Task.CompletedTask;
            });

        Assert.Empty(claude.Questions);
        Assert.Contains("The names could not be read, so nothing was sent.", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NamesThatCannotBeReadAtAFollowUp_ForgetTheConversation()
    {
        // Lines: Enter, the follow-up, Enter (store gone just before), a new question (store back), Enter, end.
        var (_, _, error, claude) = await AskAsync(
            "How was Dana?", ["", "And Sam?", "", "And Sam now?", "", ""], ["P1 led.", "P2 followed."], beforeLine: line =>
            {
                if (line == 2)
                {
                    HideStore();
                }
                else if (line == 3)
                {
                    File.Move(_temp.DatabasePath + ".away", _temp.DatabasePath);
                }

                return Task.CompletedTask;
            });

        Assert.Equal(["How was P1?", "And P2 now?"], claude.Questions);
        Assert.Contains("are forgotten", error, StringComparison.Ordinal);
        Assert.Contains("The names could not be read, so nothing was sent.", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Yes_SendsNothingForAnAmbiguousName()
    {
        await ConsentedStore.AddAsync(_temp.DatabasePath, Team, "Dana Park", Token);

        var (exit, _, error, claude) = await AskAsync("How was Dana?", yes: true, terminal: false);

        Assert.Equal(2, exit);
        Assert.Contains("\"Dana\" can mean Dana Lee (P1), Dana Park (P3)", error, StringComparison.Ordinal);
        Assert.Empty(claude.Questions);
    }

    [Fact]
    public async Task Yes_SendsNothingWhenTheNamesCannotBeRead()
    {
        // The note about Sam is the last thing written before the names are read again.
        await WithdrawAsync("P2");
        var claude = new Claude(["P1 led."]);
        using var error = new NoteWatcher(HideStore);

        var exit = await AskCommand.RunAsync(
            new AskRequest("How was Dana?", Team, _temp.DatabasePath, "sonnet", false, true, false), LensesRoot, () => new QuestionRunner(claude),
            null, TextWriter.Null, error, Token);

        Assert.Equal(2, exit);
        Assert.Contains("The names could not be read, so nothing was sent.", error.ToString(), StringComparison.Ordinal);
        Assert.Empty(claude.Questions);
    }

    [Fact]
    public async Task ARejectedKey_EndsTheConversation()
    {
        using var api = new StubApiHandler(steps: [HttpStatusCode.Unauthorized]);
        using var client = ChatClientFactory.CreateWithoutFallback("sk-test-key", api, maxRetries: 0);
        using var coach = new Coach(["", "And Sam?", "", ""], null);
        using var error = new StringWriter();

        var exit = await AskCommand.RunAsync(
            new AskRequest("How was Dana?", Team, _temp.DatabasePath, "sonnet", false, false, false), LensesRoot, () => new QuestionRunner(client),
            new AskTerminal(coach, coach.DiscardTyped), TextWriter.Null, error, Token);

        Assert.Equal(1, exit);
        Assert.Equal(1, api.Requests);
        Assert.Contains("API key rejected", error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("press Enter to finish", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhatWasTypedTooEarly_IsDroppedBeforeEachConfirmation_ButNotBeforeAFollowUp()
    {
        using var coach = new Coach(["", "And Sam?", "", ""], null);
        var claude = new Claude(["P1 led.", "P2 followed."]);
        await AskCommand.RunAsync(
            new AskRequest("How was Dana?", Team, _temp.DatabasePath, "sonnet", false, false, false), LensesRoot, () => new QuestionRunner(claude),
            new AskTerminal(coach, coach.DiscardTyped), TextWriter.Null, TextWriter.Null, Token);

        Assert.Equal([0, 2], coach.Discards);
    }

    [Fact]
    public async Task AWordThatIsAlsoAName_IsPointedOut_AndStopsYes()
    {
        await ConsentedStore.AddAsync(_temp.DatabasePath, Team, "Mark Ng", Token);

        var asked = await AskAsync("how did mark do?", ["n"]);
        var yes = await AskAsync("how did mark do?", yes: true);

        Assert.True(asked.Error.IndexOf("ordinary word: \"mark\"", StringComparison.Ordinal) < asked.Error.IndexOf("Will send:", StringComparison.Ordinal));
        Assert.Equal(2, yes.Exit);
        Assert.Contains("Nothing was sent.", yes.Error, StringComparison.Ordinal);
        Assert.Empty(yes.Claude.Questions);
    }

    [Fact]
    public async Task AFailedFollowUp_KeepsTheConversation()
    {
        var (exit, _, error, claude) = await AskAsync(
            "How was Dana?", ["", "And Sam?", "", "And Sam now?", "", ""], ["P1 led.", Claude.Declines, "P2 followed."]);

        Assert.Equal(0, exit);
        Assert.Contains("declined", error, StringComparison.Ordinal);
        Assert.Contains("P1 led.", claude.Questions[2], StringComparison.Ordinal);
        Assert.DoesNotContain("Coach: And P2?", claude.Questions[2], StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutATerminal_NothingIsSentUnlessYes()
    {
        var refused = await AskAsync("How was Dana?", terminal: false);
        var sent = await AskAsync("How was Dana?", answers: ["P1 led."], yes: true, terminal: false);

        Assert.Equal(2, refused.Exit);
        Assert.Contains("--yes", refused.Error, StringComparison.Ordinal);
        Assert.Empty(refused.Claude.Questions);
        Assert.Equal((0, "Dana Lee led.\n"), (sent.Exit, sent.Output));
        Assert.Contains("Sending: How was P1?", sent.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckOnly_NeedsNoQuestionTerminalOrKey()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exit = await AskCommand.RunAsync(
            new AskRequest(null, Team, _temp.DatabasePath, "sonnet", false, false, CheckOnly: true), LensesRoot,
            () => throw new InvalidOperationException("no key"), null, output, error, Token);

        Assert.Equal(0, exit);
        Assert.Equal("", output.ToString());
        Assert.StartsWith("Ready:", error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, Team, "sonnet", "Give a question")]
    [InlineData("Q?", "Beta", "sonnet", "No workspace 'Beta'")]
    [InlineData("Q?", Team, "gpt", "Unknown model 'gpt'. Choose one of: haiku, sonnet, opus.")]
    public async Task AProblemToFixFirst_ExitsWithTwoAndSendsNothing(string? question, string team, string model, string expected)
    {
        var (exit, output, error, claude) = await AskAsync(question, ["", ""], team: team, model: model);

        Assert.Equal((2, ""), (exit, output));
        Assert.Contains(expected, error, StringComparison.Ordinal);
        Assert.Empty(claude.Questions);
    }

    [Fact]
    public async Task AMissingKey_IsSaidBeforeTheCoachIsAsked()
    {
        using var error = new StringWriter();
        using var input = new Coach([""], null);
        var exit = await AskCommand.RunAsync(
            new AskRequest("Q?", Team, _temp.DatabasePath, "sonnet", false, false, false), LensesRoot,
            () => throw new InvalidOperationException("No API key: set it."), new AskTerminal(input, input.DiscardTyped), TextWriter.Null, error, Token);

        Assert.Equal(2, exit);
        Assert.Equal("No API key: set it.", error.ToString().Trim());
    }

    [Theory]
    [InlineData("list_sessions", "get_session_metrics", "get_findings")]
    [InlineData("list_sessions", "get_session_metrics", "get_findings", "compare_sessions", "run_lens")]
    [InlineData("list_sessions", "get_session_metrics", "get_findings", "compare_sessions", "compare_sessions")]
    public void AnotherSetOfTools_IsRefused(params string[] offered) =>
        Assert.Throws<InvalidOperationException>(() => SessionTools.RequireExpected(offered));

    [Fact]
    public void History_DropsTheOldestFirst()
    {
        var history = new AskHistory();
        history.Add("first", new string('a', AskHistory.MaxChars - 100));
        history.Add("second", new string('b', 200));

        Assert.Equal(1, history.Count);
        Assert.DoesNotContain("first", history.Prompt("now"), StringComparison.Ordinal);

        history.Add("huge", new string('c', AskHistory.MaxChars));
        Assert.Equal("now", history.Prompt("now"));
    }

    /// <summary>The coach's typed lines, with something happening just before one is read.</summary>
    private sealed class Coach(string[] lines, Func<int, Task>? beforeLine) : TextReader
    {
        private int _next;

        /// <summary>The line being waited for each time what was typed too early was dropped.</summary>
        public List<int> Discards { get; } = [];

        public void DiscardTyped() => Discards.Add(_next);

        public override string? ReadLine()
        {
            var line = _next++;
            beforeLine?.Invoke(line).GetAwaiter().GetResult();
            return line < lines.Length ? lines[line] : null;
        }
    }

    /// <summary>Keeps what is written, and does something once a note about withheld meetings is.</summary>
    private sealed class NoteWatcher(Action onNote) : StringWriter
    {
        private bool _seen;

        public override async Task WriteLineAsync(string? value)
        {
            await base.WriteLineAsync(value);
            if (!_seen && value?.StartsWith("Note: withheld", StringComparison.Ordinal) == true)
            {
                _seen = true;
                onNote();
            }
        }
    }

    /// <summary>Per question: one lookup, a summary, then the next answer. Keeps everything it was sent.</summary>
    private sealed class Claude(string[] answers) : IChatClient
    {
        public const string Declines = "<declines>";

        private readonly Queue<string> _answers = new(answers);
        private readonly List<string> _sent = [];

        public List<string> Questions { get; } = [];

        public IReadOnlyList<string> Tools { get; private set; } = [];

        public string LookupResult { get; private set; } = "";

        public string Everything => string.Join("\n", _sent);

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var all = messages.ToList();
            _sent.AddRange(all.SelectMany(m => m.Contents).Select(c => c is FunctionResultContent r ? r.Result!.ToString()! : c.ToString()!));
            _sent.AddRange(options?.Tools?.Select(t => t.Name + t.Description + ((AIFunction)t).JsonSchema.GetRawText()) ?? []);
            AIContent reply;
            var finish = ChatFinishReason.Stop;
            if (options?.Tools is not { } tools)
            {
                reply = new TextContent(_answers.Dequeue());
            }
            else if (all[^1].Contents[0] is FunctionResultContent result)
            {
                LookupResult = result.Result!.ToString()!;
                reply = new TextContent("Summary.");
            }
            else
            {
                Tools = [.. tools.Select(t => t.Name).Order(StringComparer.Ordinal)];
                var question = all[^1].Text;
                Assert.StartsWith("Today is ", question, StringComparison.Ordinal);
                Questions.Add(question[(question.IndexOf("\n\n", StringComparison.Ordinal) + 2)..]);
                reply = new FunctionCallContent("c1", "list_sessions", new Dictionary<string, object?>());
                if (_answers.Peek() == Declines)
                {
                    _answers.Dequeue();
                    finish = ChatFinishReason.ContentFilter;
                }
            }

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, [reply]))
            {
                FinishReason = finish,
                Usage = new UsageDetails { InputTokenCount = 1000, OutputTokenCount = 100 },
            });
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
