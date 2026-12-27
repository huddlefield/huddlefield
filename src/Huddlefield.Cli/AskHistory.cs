namespace Huddlefield.Cli;

/// <summary>
/// What a follow-up question carries: the earlier questions and answers as Claude saw them, pseudonyms only (ADR 0013).
/// It lives in memory only, and the caller clears it when anyone's consent, name or pseudonym changes.
/// </summary>
internal sealed class AskHistory
{
    /// <summary>About eight exchanges at the writer's 300 words. The oldest go first.</summary>
    public const int MaxChars = 12_000;

    private readonly List<(string Question, string Answer)> _exchanges = [];

    public int Count => _exchanges.Count;

    /// <summary>Both exactly as sent to and received from Claude, before any name is put in.</summary>
    public void Add(string question, string answer)
    {
        _exchanges.Add((question, answer));
        while (_exchanges.Sum(e => e.Question.Length + e.Answer.Length) > MaxChars)
        {
            _exchanges.RemoveAt(0);
        }
    }

    public void Clear() => _exchanges.Clear();

    /// <summary>The first question goes as it is; a follow-up comes after the earlier exchanges.</summary>
    public string Prompt(string question)
    {
        if (_exchanges.Count == 0)
        {
            return question;
        }

        var earlier = string.Join("\n\n", _exchanges.Select(e => $"Coach: {e.Question}\n\nYou: {e.Answer}"));
        return $"<earlier_exchanges>\n{earlier}\n</earlier_exchanges>\n\nThe coach's question now: {question}";
    }
}
