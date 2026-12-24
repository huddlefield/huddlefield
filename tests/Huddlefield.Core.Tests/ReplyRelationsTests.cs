namespace Huddlefield.Core.Tests;

public class ReplyRelationsTests
{
    private static LensFinding Reply(string code, string from, string to, string utterance, string target) =>
        new(code, [from, to], [utterance, target], "r", FindingConfidence.High);

    [Fact]
    public void Pairs_CountEachCodePerOrderedPair_InOrderOfTheFirstReply()
    {
        LensFinding[] replies =
        [
            Reply("builds_on", "sam", "dana", "u0002", "u0001"),
            Reply("challenges", "dana", "sam", "u0003", "u0002"),
            Reply("builds_on", "sam", "dana", "u0004", "u0003"),
            Reply("ignores", "sam", "dana", "u0006", "u0005"),
        ];

        var pairs = ReplyRelations.Pairs(replies);

        Assert.Equal(["sam→dana", "dana→sam"], pairs.Select(p => $"{p.From}→{p.To}"));
        Assert.Equal(2, pairs[0].Codes["builds_on"]);
        Assert.Equal(1, pairs[0].Codes["ignores"]);
        Assert.Equal(3, pairs[0].Replies);
        Assert.Equal(1, Assert.Single(pairs[1].Codes).Value);
    }

    [Fact]
    public void Pairs_RejectAFindingThatIsNotAReply() =>
        Assert.Throws<ArgumentException>(() => ReplyRelations.Pairs([new LensFinding("agrees", ["sam"], ["u0002"], "r", FindingConfidence.High)]));

    private static readonly Session Planning = new(
        "s1", "Planning", null, "test", "en",
        [new Participant("dana", "Dana", null, ConversationRole.Facilitator), new Participant("sam", "Sam", null, ConversationRole.Member)],
        [
            new Utterance("u0001", "dana", 0, 5, "Can we ship on Friday?", false),
            new Utterance("u0002", "sam", 6, 9, "Friday works.", false),
            new Utterance("u0003", "sam", 10, 14, "Who owns the tests?", false),
            new Utterance("u0004", "dana", 15, 19, "Let's talk budget.", false),
            new Utterance("u0005", "dana", 20, 24, "Any risks?", false),
        ],
        []);

    [Fact]
    public void UnansweredQuestions_AreQuestionsNoReplyTookUp_AndIgnoringDoesNotCount()
    {
        LensFinding[] replies =
        [
            Reply("agrees", "sam", "dana", "u0002", "u0001"),
            Reply("ignores", "dana", "sam", "u0004", "u0003"),
        ];

        var unanswered = ReplyRelations.UnansweredQuestions(Planning, replies);

        // u0001 was answered; u0003 was ignored; u0005 got no reply at all.
        Assert.Equal(["u0003", "u0005"], unanswered.Select(u => u.Id));
    }
}
