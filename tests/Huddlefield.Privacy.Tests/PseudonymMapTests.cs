using Huddlefield.Core;

namespace Huddlefield.Privacy.Tests;

public class PseudonymMapTests
{
    // Twelve participants, so P1 and P12 both exist; s1 speaks first and becomes P1.
    private static readonly PseudonymMap Map = Redactor.Redact(new Session(
        "id", null, null, "test.vtt", null,
        [.. Enumerable.Range(1, 12).Select(i => new Participant($"s{i}", $"Person {i}", null, ConversationRole.Unknown))],
        [.. Enumerable.Range(1, 12).Select(i => new Utterance($"u{i:0000}", $"s{i}", i, i + 0.5, "Hello.", false))],
        [])).Map;

    [Theory]
    [InlineData("P1", "Person 1")]
    [InlineData("P12", "Person 12")]
    [InlineData("P1 hands over to P12.", "Person 1 hands over to Person 12.")]
    [InlineData("P1's point, then P2.", "Person 1's point, then Person 2.")]
    [InlineData("P13 and P99 are unknown.", "P13 and P99 are unknown.")]
    [InlineData("MP1 and P1x stay; (P3) changes.", "MP1 and P1x stay; (Person 3) changes.")]
    [InlineData("No pseudonyms here.", "No pseudonyms here.")]
    public void Reidentify_ReplacesWholePseudonymsOnly(string text, string expected)
    {
        Assert.Equal(expected, Map.Reidentify(text));
    }

    [Theory]
    [InlineData("P1", "s1")]
    [InlineData("P12", "s12")]
    [InlineData("P13", null)]
    public void ParticipantId_MapsAPseudonymToItsParticipant(string pseudonym, string? id)
    {
        Assert.Equal(id, Map.ParticipantId(pseudonym));
    }

    [Theory]
    [InlineData("The P1 project, P12 and (P3).", "The P#1 project, P#12 and (P#3).")]
    [InlineData("MP1 and P1x stay as they are.", "MP1 and P1x stay as they are.")]
    public void TextThatLooksLikeAPseudonym_IsEscapedBeforeRedaction(string text, string expected)
    {
        var session = new Session(
            "id", null, null, "test.vtt", null,
            [new Participant("s1", "Dana Lee", null, ConversationRole.Unknown)],
            [new Utterance("u0001", "s1", 0, 1, text, false)],
            []);

        var redaction = Redactor.Redact(session);

        Assert.Equal(expected, redaction.Session.Utterances[0].Text);
        Assert.Equal(expected, redaction.Map.Reidentify(redaction.Session.Utterances[0].Text));
    }

    [Fact]
    public void PrivacyRedactor_ReturnsTheRedactedSessionAndItsMap()
    {
        var session = new Session(
            "id", null, null, "test.vtt", null,
            [new Participant("s1", "Dana Lee", null, ConversationRole.Facilitator)],
            [new Utterance("u0001", "s1", 0, 1, "Dana here.", false)],
            []);

        var redaction = new PrivacyRedactor().Redact(session);

        Assert.Equal("P1 here.", redaction.Session.Utterances[0].Text);
        Assert.Equal("Dana Lee here.", redaction.Reidentifier.Reidentify(redaction.Session.Utterances[0].Text));
    }
}
