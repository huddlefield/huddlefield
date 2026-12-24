namespace Huddlefield.Core.Tests;

public class SessionValidatorTests
{
    private static readonly Participant Dana = new("dana", "Dana", null, ConversationRole.Unknown);
    private static readonly Participant Sam = new("sam", "Sam", null, ConversationRole.Unknown);

    private static Session CreateSession(IReadOnlyList<Participant> participants, IReadOnlyList<Utterance> utterances) =>
        new("s1", "Team sync", null, "test", "en", participants, utterances, []);

    private static Session ValidSession() => CreateSession(
        [Dana, Sam],
        [
            new("u0001", "dana", 1.0, 9.5, "Let's start.", false),
            new("u0002", "sam", 10.0, 13.2, "Works for me.", false),
        ]);

    [Fact]
    public void ValidSession_HasNoErrors()
    {
        Assert.Empty(SessionValidator.Validate(ValidSession()));
    }

    [Fact]
    public void DuplicateUtteranceId_IsReported()
    {
        var session = ValidSession() with
        {
            Utterances =
            [
                new("u0001", "dana", 1.0, 2.0, "One.", false),
                new("u0001", "sam", 3.0, 4.0, "Two.", false),
            ],
        };

        var error = Assert.Single(SessionValidator.Validate(session));
        Assert.Equal("Utterance id 'u0001' is used more than once.", error);
    }

    [Fact]
    public void UtteranceWithUnknownParticipant_IsReported()
    {
        var session = ValidSession() with
        {
            Utterances = [new("u0001", "priya", 1.0, 2.0, "Hello.", false)],
        };

        var error = Assert.Single(SessionValidator.Validate(session));
        Assert.Equal("Utterance u0001 references unknown participant 'priya'.", error);
    }

    [Fact]
    public void DuplicateParticipantId_IsReported()
    {
        var session = ValidSession() with
        {
            Participants = [Dana, Sam, Dana with { DisplayLabel = "Dana again" }],
        };

        var error = Assert.Single(SessionValidator.Validate(session));
        Assert.Equal("Participant id 'dana' is used more than once.", error);
    }

    [Fact]
    public void UtteranceEndingBeforeItStarts_IsReported()
    {
        var session = ValidSession() with
        {
            Utterances = [new("u0001", "dana", 5.0, 4.0, "Backwards.", false)],
        };

        var error = Assert.Single(SessionValidator.Validate(session));
        Assert.Equal("Utterance u0001 ends (4s) before it starts (5s).", error);
    }

    [Fact]
    public void UtteranceWithoutTiming_IsValid()
    {
        var session = ValidSession() with
        {
            Utterances = [new("u0001", "dana", null, null, "No timing.", false)],
        };

        Assert.Empty(SessionValidator.Validate(session));
    }

    [Fact]
    public void EveryParticipantWithAPseudonym_IsValid()
    {
        var session = ValidSession() with { Participants = [Dana with { Pseudonym = "P3" }, Sam with { Pseudonym = "P1" }] };

        Assert.Empty(SessionValidator.Validate(session));
    }

    [Fact]
    public void P0_IsOnlyForTheUnknownSpeaker()
    {
        var unknown = new Participant(Participant.UnknownSpeakerId, "Unknown speaker", "P0", ConversationRole.Unknown);
        var valid = ValidSession() with
        {
            Participants = [Dana with { Pseudonym = "P3" }, Sam with { Pseudonym = "P1" }, unknown],
        };
        var invalid = ValidSession() with { Participants = [Dana with { Pseudonym = "P0" }, Sam with { Pseudonym = "P1" }] };

        Assert.Empty(SessionValidator.Validate(valid));
        Assert.Equal("Pseudonym 'P0' is reserved for the unknown speaker.", Assert.Single(SessionValidator.Validate(invalid)));
    }

    [Fact]
    public void SomeParticipantsWithAPseudonym_IsReported()
    {
        var session = ValidSession() with { Participants = [Dana with { Pseudonym = "P1" }, Sam] };

        var error = Assert.Single(SessionValidator.Validate(session));
        Assert.Equal("Some participants have a pseudonym and some don't: either every participant has one or none does.", error);
    }

    [Fact]
    public void SharedPseudonym_IsReported()
    {
        var session = ValidSession() with { Participants = [Dana with { Pseudonym = "P1" }, Sam with { Pseudonym = "P1" }] };

        var error = Assert.Single(SessionValidator.Validate(session));
        Assert.Equal("Pseudonym 'P1' is used more than once.", error);
    }

    [Theory]
    [InlineData("p1")]
    [InlineData("P01")]
    [InlineData("P")]
    [InlineData("Dana")]
    [InlineData("P1 ")]
    public void MalformedPseudonym_IsReported(string pseudonym)
    {
        var session = ValidSession() with { Participants = [Dana with { Pseudonym = pseudonym }, Sam with { Pseudonym = "P2" }] };

        var error = Assert.Single(SessionValidator.Validate(session));
        Assert.Equal($"Pseudonym '{pseudonym}' must be P followed by a number, e.g. P3.", error);
    }
}
