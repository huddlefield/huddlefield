using System.Text.RegularExpressions;

namespace Huddlefield.Core;

/// <summary>
/// Deterministic turn-taking metrics for a <see cref="Session"/>. No model involved.
/// </summary>
/// <remarks>
/// Assumes the session passes <see cref="SessionValidator"/> (known speakers, no negative durations).
/// <list type="bullet">
/// <item>Speaking seconds: sum of end − start per utterance; untimed utterances are skipped. Overlapping
/// time counts for both speakers.</item>
/// <item>Length: from the earliest start to the latest end of the timed utterances, so pauses count and overlaps count
/// once.</item>
/// <item>Words: whitespace-separated tokens containing at least one letter or digit.</item>
/// <item>Turns: a run of consecutive utterances by the same participant is one turn.</item>
/// <item>Interruptions: utterances flagged <see cref="Utterance.Overlap"/>; given by their speaker, received
/// by the speaker of the previous utterance.</item>
/// <item>Questions: utterances whose text contains '?' outside a link.</item>
/// </list>
/// </remarks>
public static partial class TurnTakingMetrics
{
    /// <summary>The one question rule, shared with <see cref="ReplyRelations.UnansweredQuestions"/>.</summary>
    public static bool IsQuestion(Utterance utterance)
    {
        ArgumentNullException.ThrowIfNull(utterance);
        return Link().Replace(utterance.Text, LinkPunctuation).Contains('?', StringComparison.Ordinal);
    }

    // Privacy trims trailing punctuation off a link before redacting it, so a '?' right after one reaches the lenses.
    private static string LinkPunctuation(Match link) => link.Value[link.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')').Length..];

    // A '?' inside a link is a query string, not a question: the lenses only see "[url]" there. The same pattern as
    // Privacy's ContactDetails, which redacts links (Core can't reference Privacy).
    [GeneratedRegex(@"(?:\b(?:https?://|www\.)|\b[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+(?=/))[^\s<>""']+", RegexOptions.None, 1000)]
    private static partial Regex Link();

    public static TurnTakingResult Calculate(Session session)
    {
        ArgumentNullException.ThrowIfNull(session);

        var seconds = new Dictionary<string, double>(StringComparer.Ordinal);
        var words = new Dictionary<string, int>(StringComparer.Ordinal);
        var turns = new Dictionary<string, int>(StringComparer.Ordinal);
        var given = new Dictionary<string, int>(StringComparer.Ordinal);
        var received = new Dictionary<string, int>(StringComparer.Ordinal);
        var questions = new Dictionary<string, int>(StringComparer.Ordinal);
        var interruptions = new List<Interruption>();

        double? firstStart = null;
        double? lastEnd = null;

        Utterance? previous = null;
        foreach (var utterance in session.Utterances)
        {
            var speaker = utterance.ParticipantId;

            if (utterance.StartSeconds is { } start && utterance.EndSeconds is { } end)
            {
                Increment(seconds, speaker, end - start);
                firstStart = Math.Min(firstStart ?? start, start);
                lastEnd = Math.Max(lastEnd ?? end, end);
            }

            Increment(words, speaker, CountWords(utterance.Text));

            if (previous is null || previous.ParticipantId != speaker)
            {
                Increment(turns, speaker, 1);
            }

            if (utterance.Overlap && previous is not null && previous.ParticipantId != speaker)
            {
                Increment(given, speaker, 1);
                Increment(received, previous.ParticipantId, 1);
                interruptions.Add(new Interruption(utterance.Id, speaker, previous.ParticipantId, utterance.StartSeconds));
            }

            if (IsQuestion(utterance))
            {
                Increment(questions, speaker, 1);
            }

            previous = utterance;
        }

        var totalSeconds = seconds.Values.Sum();
        var totalWords = words.Values.Sum();

        var participants = session.Participants
            .Select(p =>
            {
                var participantSeconds = seconds.GetValueOrDefault(p.Id);
                var participantWords = words.GetValueOrDefault(p.Id);
                return new ParticipantTurnTaking(
                    p.Id,
                    participantSeconds,
                    totalSeconds > 0 ? participantSeconds / totalSeconds : null,
                    participantWords,
                    totalWords > 0 ? (double)participantWords / totalWords : null,
                    turns.GetValueOrDefault(p.Id),
                    given.GetValueOrDefault(p.Id),
                    received.GetValueOrDefault(p.Id),
                    questions.GetValueOrDefault(p.Id));
            })
            .ToList();

        return new TurnTakingResult(totalSeconds, totalWords, participants, interruptions, lastEnd - firstStart);
    }

    private static int CountWords(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Count(token => token.Any(char.IsLetterOrDigit));

    private static void Increment(Dictionary<string, double> totals, string key, double amount) =>
        totals[key] = totals.GetValueOrDefault(key) + amount;

    private static void Increment(Dictionary<string, int> totals, string key, int amount) =>
        totals[key] = totals.GetValueOrDefault(key) + amount;
}
