using System.Globalization;
using Huddlefield.Llm;
using Huddlefield.Privacy;
using Microsoft.Extensions.AI;

namespace Huddlefield.Cli;

/// <summary>
/// <c>huddlefield ask "question" --team</c> (ADR 0019): names in the question become pseudonyms here, the coach sees the coded
/// question and presses Enter, and the answer shows names again. Follow-ups carry the earlier coded exchanges until
/// anyone's name, pseudonym or consent changes. Only the answer goes to stdout.
/// </summary>
/// <remarks>Exit codes: 0 done, 1 the last question failed, 2 a problem to fix first (store, team, model, key, or with
/// <c>--yes</c> a name that can't become a code), 130 stopped.</remarks>
public sealed class AskCommand
{
    public const string DefaultModel = "sonnet";

    private readonly AskRequest _request;
    private readonly string _databasePath;
    private readonly ModelEntry _model;
    private readonly QuestionRunner _runner;
    private readonly IReadOnlyList<AIFunction> _tools;
    private readonly TextWriter _output;
    private readonly TextWriter _error;
    private readonly AskHistory _history = new();
    private AskPeople? _people;
    private string? _note;
    private decimal _totalCost;
    private int _asked;

    private AskCommand(
        AskRequest request, string databasePath, ModelEntry model, QuestionRunner runner, IReadOnlyList<AIFunction> tools, TextWriter output, TextWriter error)
    {
        _request = request;
        _databasePath = databasePath;
        _model = model;
        _runner = runner;
        _tools = tools;
        _output = output;
        _error = error;
    }

    /// <param name="lensesRoot">The shipped <c>lenses/</c> folder.</param>
    /// <param name="createRunner">Creates the client for Claude; called only when a question will be asked.</param>
    /// <param name="terminal">Where the coach types, or null when there is no terminal.</param>
    public static async Task<int> RunAsync(
        AskRequest request, string lensesRoot, Func<QuestionRunner> createRunner, AskTerminal? terminal, TextWriter output, TextWriter error,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(createRunner);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        try
        {
            return await StartAsync(request, lensesRoot, createRunner, terminal, output, error, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await error.WriteLineAsync("\nStopped.").ConfigureAwait(false);
            return 130;
        }
    }

    private static async Task<int> StartAsync(
        AskRequest request, string lensesRoot, Func<QuestionRunner> createRunner, AskTerminal? terminal, TextWriter output, TextWriter error,
        CancellationToken cancellationToken)
    {
        if (!request.CheckOnly && Problem(request, terminal) is { } problem)
        {
            await error.WriteLineAsync(problem).ConfigureAwait(false);
            return 2;
        }

        if (await StoreAccess.FullPathAsync(request.DatabasePath, error).ConfigureAwait(false) is not { } databasePath
            || await McpCommand.CheckAsync(request.Team, databasePath, error, cancellationToken).ConfigureAwait(false) is not null)
        {
            return 2;
        }

        ModelEntry? model = null;
        QuestionRunner? runner = null;
        SessionTools session;
        try
        {
            if (!request.CheckOnly)
            {
                model = FindModel(request.Model, lensesRoot);
                runner = createRunner();
            }

            var lenses = await McpCommand.LensesAsync(lensesRoot, error, cancellationToken).ConfigureAwait(false);
            session = await SessionTools.StartAsync(databasePath, request.Team, lenses, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            await error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 2;
        }

        await using (session.ConfigureAwait(false))
        {
            // Before anything is paid for: a question about withheld meetings would cost money and answer nothing.
            if (await AskPeople.ReadAsync(databasePath, request.Team, cancellationToken).ConfigureAwait(false) is not { } people)
            {
                await error.WriteLineAsync("The names could not be read, so ask can't be used. Nothing was sent.").ConfigureAwait(false);
                return 2;
            }

            if (people.Note is { } note)
            {
                await error.WriteLineAsync(note).ConfigureAwait(false);
            }

            if (model is null || runner is null)
            {
                await error.WriteLineAsync("Ready: the store opens and offers exactly the expected session tools. Nothing was sent.").ConfigureAwait(false);
                return 0;
            }

            var ask = new AskCommand(request, databasePath, model, runner, session.Tools, output, error) { _note = people.Note };
            return request.Yes
                ? await ask.OnceAsync(cancellationToken).ConfigureAwait(false)
                : await ask.TalkAsync(terminal!, cancellationToken).ConfigureAwait(false);
        }
    }

    private static string? Problem(AskRequest request, AskTerminal? terminal) =>
        string.IsNullOrWhiteSpace(request.Question)
            ? "Give a question, such as: huddlefield ask \"Who spoke the most?\" --team <team>"
        : terminal is null && !request.Yes
            ? "There is no terminal to ask before sending. Add --yes to send the question without asking."
        : null;

    // A price is needed before anything is sent: without one the $1.00 limit couldn't be kept.
    private static ModelEntry FindModel(string name, string lensesRoot)
    {
        var catalog = ModelCatalog.Load(lensesRoot);
        var model = catalog.Find(name) ?? throw new InvalidOperationException($"Unknown model '{name}'. Choose one of: {catalog.Names}.");
        return ModelPrices.Knows(model.Name)
            ? model
            : throw new InvalidOperationException($"There is no price for the model '{model.Name}', so its cost can't be limited. Choose another one.");
    }

    /// <summary><c>--yes</c>: sends the question without asking, prints the answer and stops.</summary>
    private async Task<int> OnceAsync(CancellationToken cancellationToken)
    {
        await ReadPeopleAsync(cancellationToken).ConfigureAwait(false);
        if (await CodedAsync(_request.Question!, wordsStopIt: true).ConfigureAwait(false) is not { } question)
        {
            return 2;
        }

        await SayAsync($"Sending: {question}").ConfigureAwait(false);
        var (code, _) = await AskAsync(question, cancellationToken).ConfigureAwait(false);
        return code;
    }

    /// <summary>Asks before every send, then takes follow-ups until an empty line.</summary>
    private async Task<int> TalkAsync(AskTerminal terminal, CancellationToken cancellationToken)
    {
        var code = 0;
        var typed = _request.Question;
        while (!string.IsNullOrEmpty(typed))
        {
            if (await ApprovedAsync(typed, terminal, cancellationToken).ConfigureAwait(false) is { } question)
            {
                (code, var keyRejected) = await AskAsync(question, cancellationToken).ConfigureAwait(false);
                if (keyRejected)
                {
                    return code;
                }
            }

            var kind = _history.Count > 0 ? "a follow-up" : "a question";
            typed = await ReadLineAsync(terminal, $"\nAsk {kind}, or press Enter to finish: ", cancellationToken).ConfigureAwait(false);
        }

        return code;
    }

    /// <summary>The coded question once the coach has seen it and pressed Enter; null if it isn't to be sent.</summary>
    private async Task<string?> ApprovedAsync(string typed, AskTerminal terminal, CancellationToken cancellationToken)
    {
        await RefreshAsync(cancellationToken).ConfigureAwait(false);
        while (true)
        {
            if (await CodedAsync(typed, wordsStopIt: false).ConfigureAwait(false) is not { } question)
            {
                return null;
            }

            var earlier = _history.Count switch
            {
                0 => "",
                1 => " (with the last 1 coded question and answer)",
                var count => $" (with the last {count} coded questions and answers)",
            };
            await SayAsync($"Will send{earlier}: {question}").ConfigureAwait(false);

            // Only an Enter pressed after the coded question is on screen counts; an earlier one (or a paste) is dropped.
            terminal.DiscardTyped();
            var reply = await ReadLineAsync(terminal, "Press Enter to send it (paid), or type n to cancel: ", cancellationToken).ConfigureAwait(false);
            if (reply is null || !(reply.Length == 0 || reply.Equals("y", StringComparison.OrdinalIgnoreCase) || reply.Equals("yes", StringComparison.OrdinalIgnoreCase)))
            {
                await SayAsync("Not sent.").ConfigureAwait(false);
                return null;
            }

            // Names, codes and consent can change while this waits, so look again before anything is sent.
            if (!await RefreshAsync(cancellationToken).ConfigureAwait(false))
            {
                return question;
            }

            await SayAsync("Someone's name, code or consent changed while this waited, so please look again.").ConfigureAwait(false);
        }
    }

    /// <summary>The question with pseudonyms for names, or null after saying why nothing was sent.</summary>
    private async Task<string?> CodedAsync(string typed, bool wordsStopIt)
    {
        const string Unreadable = "The names could not be read, so nothing was sent.";
        if (_people is null)
        {
            // Sending it anyway could send a name (rule 2), and the coach may press Enter out of habit.
            await SayAsync(Unreadable).ConfigureAwait(false);
            return null;
        }

        try
        {
            var question = _people.Names.WithCodes(typed);
            if (_people.Names.LeftAsWords(typed) is { Count: > 0 } words)
            {
                await SayAsync(
                    $"Left as an ordinary word: {string.Join(", ", words.Select(w => $"\"{w}\""))}. If you mean the person, use the full name with capitals, or the code."
                    + (wordsStopIt ? " Nothing was sent." : "")).ConfigureAwait(false);
                return wordsStopIt ? null : question;
            }

            return question;
        }
        catch (AmbiguousNameException ex)
        {
            await SayAsync($"{ex.Message} Nothing was sent.").ConfigureAwait(false);
            return null;
        }
        catch (InvalidOperationException)
        {
            await SayAsync(Unreadable).ConfigureAwait(false);
            return null;
        }
    }

    /// <summary>Reads the people again. True if anything about them changed: the earlier exchanges are then forgotten, and
    /// the question must be coded and shown again.</summary>
    private async Task<bool> RefreshAsync(CancellationToken cancellationToken)
    {
        var before = _people;
        await ReadPeopleAsync(cancellationToken).ConfigureAwait(false);
        if (before is not null && _people is not null && before.SameAs(_people))
        {
            return false;
        }

        if (_history.Count > 0)
        {
            _history.Clear();
            await SayAsync(
                "Someone's consent, name or code changed, or couldn't be checked, so the earlier questions and answers "
                + "are forgotten. Ask this one so that it makes sense on its own.").ConfigureAwait(false);
        }

        return true;
    }

    // Says whose meetings are withheld whenever that changed, so the coach knows before paying for a question.
    private async Task ReadPeopleAsync(CancellationToken cancellationToken)
    {
        _people = await AskPeople.ReadAsync(_databasePath, _request.Team, cancellationToken).ConfigureAwait(false);
        if (_people is not null && _people.Note != _note)
        {
            _note = _people.Note;
            if (_note is not null)
            {
                await SayAsync(_note).ConfigureAwait(false);
            }
        }
    }

    private async Task<(int Code, bool KeyRejected)> AskAsync(string question, CancellationToken cancellationToken)
    {
        var answer = await _runner.AskAsync(
            _history.Prompt(question), DateOnly.FromDateTime(DateTime.Now), _tools, _model, cancellationToken).ConfigureAwait(false);
        if (answer.CostUsd > 0)
        {
            _totalCost += answer.CostUsd;
            _asked++;
            var total = _asked > 1 ? $" (total so far: {Dollars(_totalCost)})" : "";
            await SayAsync($"Cost: about {Dollars(answer.CostUsd)}{total}").ConfigureAwait(false);
        }

        // After the cost, so what a stopped question took is still shown.
        cancellationToken.ThrowIfCancellationRequested();
        if (answer.Text is not { } text)
        {
            await SayAsync(answer.Problem!).ConfigureAwait(false);
            return (1, answer.KeyRejected);
        }

        _history.Add(question, text);
        await _output.WriteLineAsync(_request.Codes ? text : WithNames(text)).ConfigureAwait(false);
        return (0, false);
    }

    // The answer is paid for, so it is shown with codes if the names can't be put in.
    private string WithNames(string answer)
    {
        try
        {
            return _people!.Names.WithNames(answer);
        }
        catch (InvalidOperationException)
        {
            return answer;
        }
    }

    private static string Dollars(decimal amount) => amount.ToString("$0.0000", CultureInfo.InvariantCulture);

    private Task SayAsync(string text) => _error.WriteLineAsync(text);

    // A trimmed line, or null at the end of input. The prompt goes to stderr: stdout is the answer. The console can't
    // cancel a read, so it waits on another thread and Ctrl+C ends the command at once.
    private async Task<string?> ReadLineAsync(AskTerminal terminal, string prompt, CancellationToken cancellationToken)
    {
        await _error.WriteAsync(prompt).ConfigureAwait(false);
        await _error.FlushAsync(cancellationToken).ConfigureAwait(false);
        var line = await Task.Run(terminal.Input.ReadLine, CancellationToken.None).WaitAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return line?.Trim();
    }
}
