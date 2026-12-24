namespace Huddlefield.Core.Tests;

public class IdentityResolverTests
{
    private static readonly Person Sarah = new(Guid.NewGuid(), "P1", "Sarah Chen", ["Sarah Chen"]);
    private static readonly Person Tom = new(Guid.NewGuid(), "P2", "Tom Ruiz", ["Tom Ruiz", "Speaker 2"]);
    private static readonly Person Zoe = new(Guid.NewGuid(), "P5", "Zoë Müller", ["Zoë Müller"]);

    private static Session CreateSession(params string[] labels)
    {
        var participants = labels.Select((label, i) => new Participant($"s{i + 1}", label, null, ConversationRole.Unknown)).ToList();
        var utterances = participants.Select((p, i) => new Utterance($"u{i + 1:0000}", p.Id, i, i + 1, "Hello.", false)).ToList();
        return new Session("id", null, null, "test.vtt", null, participants, utterances, []);
    }

    private static Session WithUnknownSpeaker(Session session) => session with
    {
        Participants = [.. session.Participants, new Participant(Participant.UnknownSpeakerId, "Unknown speaker", null, ConversationRole.Unknown)],
    };

    private static LabelResolution Single(string label, params Person[] people) =>
        Assert.Single(IdentityResolver.Resolve(CreateSession(label), people).Labels);

    [Theory]
    [InlineData("Sarah Chen")]
    [InlineData("  Sarah Chen ")]
    public void ExactAlias_Links(string label)
    {
        var result = Single(label, Sarah, Tom);

        Assert.Same(Sarah, result.Match);
        Assert.Empty(result.Suggestions);
    }

    [Fact]
    public void ExactAlias_IsCaseSensitive_SoADifferentCaseIsOnlySuggested()
    {
        var result = Single("sarah chen", Sarah);

        Assert.Null(result.Match);
        Assert.Equal([Sarah], result.Suggestions);
    }

    [Theory]
    [InlineData("Chen, Sarah")]
    [InlineData("S. Chen")]
    [InlineData("S Chen")]
    [InlineData("SARAH CHEN")]
    public void CloseMatch_IsSuggestedNeverLinked(string label)
    {
        var result = Single(label, Sarah, Tom);

        Assert.Null(result.Match);
        Assert.Equal([Sarah], result.Suggestions);
    }

    [Theory]
    [InlineData("Zoe Muller")]
    [InlineData("Müller, Zoë")]
    [InlineData("Z. Muller")]
    public void CloseMatch_IgnoresAccents(string label) => Assert.Equal([Zoe], Single(label, Zoe).Suggestions);

    [Fact]
    public void CloseMatch_WorksFromAnInitialAliasToAFullLabel()
    {
        var initials = Sarah with { Aliases = ["S. Chen"], DisplayName = "S. Chen" };

        Assert.Equal([initials], Single("Sarah Chen", initials).Suggestions);
    }

    [Theory]
    // Same surname, different first name: two people, not a typo.
    [InlineData("Sam Chen")]
    [InlineData("Chen")]
    [InlineData("T. Chen")]
    [InlineData("Speaker 3")]
    public void NoMatch_IsUnresolved(string label)
    {
        var result = Single(label, Sarah, Tom);

        Assert.Null(result.Match);
        Assert.Empty(result.Suggestions);
    }

    [Fact]
    public void SeveralCloseMatches_AreAllSuggestedInPseudonymOrder()
    {
        var other = new Person(Guid.NewGuid(), "P7", "Simon Chen", ["Simon Chen"]);

        Assert.Equal([Sarah, other], Single("S. Chen", other, Sarah).Suggestions);
    }

    [Fact]
    public void UnknownSpeaker_NeedsNoLink()
    {
        var session = WithUnknownSpeaker(CreateSession("Sarah Chen"));

        var resolution = IdentityResolver.Resolve(session, [Sarah]);

        Assert.True(resolution.IsComplete);
        Assert.Equal("s1", Assert.Single(resolution.Labels).Participant.Id);
    }

    [Fact]
    public void AllLinked_IsComplete()
    {
        var resolution = IdentityResolver.Resolve(CreateSession("Sarah Chen", "Speaker 2"), [Sarah, Tom]);

        Assert.True(resolution.IsComplete);
        Assert.Empty(resolution.Unlinked);
        Assert.Empty(resolution.SharedPeople);
    }

    [Fact]
    public void OneLabelUnlinked_IsIncomplete()
    {
        var resolution = IdentityResolver.Resolve(CreateSession("Sarah Chen", "S. Chen", "Speaker 9"), [Sarah, Tom]);

        Assert.False(resolution.IsComplete);
        Assert.Equal(["S. Chen", "Speaker 9"], resolution.Unlinked.Select(l => l.Participant.DisplayLabel));
    }

    [Fact]
    public void TwoLabelsLinkedToOnePerson_AreReportedAndIncomplete()
    {
        var tom = Tom with { Aliases = ["Tom Ruiz", "Speaker 2"] };

        var resolution = IdentityResolver.Resolve(CreateSession("Tom Ruiz", "Sarah Chen", "Speaker 2"), [Sarah, tom]);

        Assert.False(resolution.IsComplete);
        var shared = Assert.Single(resolution.SharedPeople);
        Assert.Equal(tom.Id, shared.Key);
        Assert.Equal(["Tom Ruiz", "Speaker 2"], shared.Select(l => l.Participant.DisplayLabel));
    }

    [Fact]
    public void Apply_SetsWorkspacePseudonymsAndP0ForTheUnknownSpeaker()
    {
        var session = WithUnknownSpeaker(CreateSession("Speaker 2", "Sarah Chen"));

        var applied = IdentityResolver.Apply(session, IdentityResolver.Resolve(session, [Sarah, Tom]));

        Assert.Equal(["P2", "P1", IdentityResolver.UnknownSpeakerPseudonym], applied.Participants.Select(p => p.Pseudonym));
        Assert.Equal("P0", IdentityResolver.UnknownSpeakerPseudonym);
        Assert.Equal(session.Utterances, applied.Utterances);
    }

    [Fact]
    public void Apply_IncompleteResolution_Throws()
    {
        var session = CreateSession("Speaker 9");

        Assert.Throws<InvalidOperationException>(() => IdentityResolver.Apply(session, IdentityResolver.Resolve(session, [Sarah])));
    }
}
