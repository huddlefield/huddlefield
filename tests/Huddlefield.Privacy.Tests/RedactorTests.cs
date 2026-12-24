using System.Text.Json;
using Huddlefield.Core;
using Huddlefield.Ingest;

namespace Huddlefield.Privacy.Tests;

public class RedactorTests
{
    private static readonly string[] SampleNames = ["Dana Lee", "Dana", "Lee", "Sam Ortiz", "Sam", "Ortiz", "Priya Nair", "Priya", "Nair"];

    private static async Task<(Session Session, RedactionResult Result)> RedactSampleAsync()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "samples", "team-sync.vtt");
        var session = await VttAdapter.ReadAsync(path, TestContext.Current.CancellationToken);
        return (session, Redactor.Redact(session));
    }

    // Participants s1 = "Dana Lee", s2 = "Sam Ortiz" unless given; one utterance per text, spoken by s1.
    private static Session CreateSession(string text, params string[] labels)
    {
        if (labels.Length == 0)
        {
            labels = ["Dana Lee", "Sam Ortiz"];
        }

        var participants = labels.Select((label, i) => new Participant($"s{i + 1}", label, null, ConversationRole.Unknown)).ToList();
        return new Session("id", "Title with Dana Lee", null, "dana-lee.vtt", null, participants,
            [new Utterance("u0001", "s1", 0, 1, text, false)], ["Warning mentioning Dana Lee"]);
    }

    private static string RedactText(string text, params string[] labels) =>
        Redactor.Redact(CreateSession(text, labels)).Session.Utterances[0].Text;

    [Fact]
    public async Task Sample_NoRealNameSurvivesAnywhere()
    {
        var (_, result) = await RedactSampleAsync();

        var json = JsonSerializer.Serialize(result.Session);

        Assert.All(SampleNames, name => Assert.DoesNotContain(name, json, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Sample_PseudonymsFollowOrderOfFirstSpeaking()
    {
        var (_, result) = await RedactSampleAsync();

        Assert.Equal(new[] { "P1", "P2", "P3" }, result.Session.Participants.Select(p => p.Pseudonym));
        Assert.Equal(new[] { "P1", "P2", "P3", "P1" }, result.Session.Utterances.Take(4).Select(u => u.Pseudonym));
    }

    [Fact]
    public async Task Sample_FirstNameInTextBecomesPseudonym()
    {
        // u0004 Dana: "Let's take that offline. Sam, can you own the release notes?"
        var (_, result) = await RedactSampleAsync();

        Assert.Equal("Let's take that offline. P2, can you own the release notes?", result.Session.Utterances[3].Text);
    }

    [Fact]
    public async Task Sample_IdsTimingAndOverlapArePreserved()
    {
        var (session, result) = await RedactSampleAsync();

        Assert.Equal(session.Utterances.Select(u => (u.Id, u.StartSeconds, u.EndSeconds, u.Overlap)),
            result.Session.Utterances.Select(u => (u.Id, u.StartSeconds, u.EndSeconds, u.Overlap)));
    }

    [Fact]
    public async Task Sample_MapRestoresNames()
    {
        var (_, result) = await RedactSampleAsync();

        Assert.True(result.Map.TryGetLabel("P3", out var label));
        Assert.Equal("Priya Nair", label);
        Assert.False(result.Map.TryGetLabel("P9", out _));
    }

    [Fact]
    public void MapDoesNotRevealNamesThroughToString()
    {
        var result = Redactor.Redact(CreateSession("Hi."));

        Assert.DoesNotContain("Dana", result.Map.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Dana", result.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Dana Lee said so.", "P1 said so.")]
    [InlineData("Ask Lee.", "Ask P1.")]
    [InlineData("That was Dana's idea.", "That was P1's idea.")]
    [InlineData("DANA, look.", "P1, look.")]
    [InlineData("Samantha and Sam.", "Samantha and P2.")]
    [InlineData("Sam Ortiz and Dana Lee.", "P2 and P1.")]
    public void NamesInText_AreReplaced(string text, string expected)
    {
        Assert.Equal(expected, RedactText(text));
    }

    [Theory]
    [InlineData("We will ship.", "We will ship.")]
    [InlineData("Will, can you ship?", "P2, can you ship?")]
    [InlineData("Mark the date.", "P1 the date.")]
    public void NameMatching_FollowsTheNamesCapitalization(string text, string expected)
    {
        // Option A: "will" stays a word; a capitalized "Will"/"Mark" is treated as the name (accepted over-redaction).
        Assert.Equal(expected, RedactText(text, "Mark Chen", "Will Park"));
    }

    public static TheoryData<string, string, string[]> SharedNameParts => new()
    {
        { "Sam and Sam Lee agreed.", "[person] and P2 agreed.", ["Sam Ortiz", "Sam Lee"] },
        { "Sam spoke.", "[person] spoke.", ["Sam Ortiz", "Sam Lee", "Sam Cruz"] },
    };

    [Theory]
    [MemberData(nameof(SharedNameParts))]
    public void NamePartSharedByParticipants_BecomesPersonPlaceholder(string text, string expected, string[] labels) =>
        Assert.Equal(expected, RedactText(text, labels));

    [Theory]
    [InlineData("Ask Smith or Jones.", "Ask P1 or P1.", "Ann Smith-Jones")]
    [InlineData("Jose and José agreed.", "P1 and P1 agreed.", "José Ruiz")]
    public void HyphenatedAndAccentedNames_AreReplaced(string text, string expected, string label)
    {
        Assert.Equal(expected, RedactText(text, label));
    }

    // CI runs this test with DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1: without ICU "Jose" would stay in the text for
    // José, so redaction refuses rather than leave a name for the model (rule 2). Every name goes through accent
    // folding, ASCII ones too, so no transcript is redacted at all.
    [Fact]
    public void WithoutIcu_RedactionRefuses()
    {
        Assert.SkipWhen(AccentFolding.IsAvailable, "This system has ICU; CI runs this test without it.");

        Assert.Throws<InvalidOperationException>(() => RedactText("Jose and José agreed.", "José Ruiz"));
        Assert.Throws<InvalidOperationException>(() => RedactText("Dana agreed.", "Dana Lee"));
    }

    [Fact]
    public void ParticipantWhoNeverSpeaks_GetsTheLastPseudonym()
    {
        var session = CreateSession("Hi.", "Dana Lee", "Sam Ortiz", "Priya Nair");

        var participants = Redactor.Redact(session).Session.Participants.Select(p => p.Pseudonym);

        Assert.Equal(new[] { "P1", "P2", "P3" }, participants);
    }

    [Fact]
    public void UnknownSpeakerLabel_IsNotTreatedAsAName()
    {
        var session = CreateSession("The speaker is unknown.") with
        {
            Participants =
            [
                new Participant("s1", "Dana Lee", null, ConversationRole.Unknown),
                new Participant(Participant.UnknownSpeakerId, "Unknown speaker", null, ConversationRole.Unknown),
            ],
        };

        var result = Redactor.Redact(session);

        Assert.Equal("The speaker is unknown.", result.Session.Utterances[0].Text);
        Assert.Equal(new[] { "P1", "P2" }, result.Session.Participants.Select(p => p.Pseudonym));
    }

    [Theory]
    [InlineData("Mail dana.lee@example.com today.", "Mail [email] today.")]
    [InlineData("Call +1 (403) 555-0199 now.", "Call [phone] now.")]
    [InlineData("Call 403-555-0199 now.", "Call [phone] now.")]
    [InlineData("Call 4035550199 now.", "Call [phone] now.")]
    [InlineData("Dana (dana@example.com) agreed.", "P1 ([email]) agreed.")]
    [InlineData("See https://www.linkedin.com/in/someone for details.", "See [url] for details.")]
    [InlineData("The server is 10.0.0.12 today.", "The server is [ip] today.")]
    [InlineData("Ping @dlee on chat.", "Ping [handle] on chat.")]
    public void ContactDetails_AreReplaced(string text, string expected)
    {
        Assert.Equal(expected, RedactText(text));
    }

    [Theory]
    [InlineData("We ship on 2026-10-24 at 10:30.")]
    [InlineData("Friday the 24th works.")]
    [InlineData("Totals were 1250000 last quarter.")]
    public void DatesTimesAndNumbers_AreNotPhoneNumbers(string text)
    {
        Assert.Equal(text, RedactText(text));
    }

    // ADR 0007: workspace pseudonyms from identity resolution are used as given, not renumbered by speaking order.
    private static Session WithPseudonyms(Session session, params string[] pseudonyms) => session with
    {
        Participants = [.. session.Participants.Select((p, i) => p with { Pseudonym = pseudonyms[i] })],
    };

    [Fact]
    public void GivenPseudonyms_AreUsedAsGiven()
    {
        var session = WithPseudonyms(CreateSession("Sam Ortiz agrees with Dana."), "P7", "P3");

        var result = Redactor.Redact(session);

        Assert.Equal(["P3", "P7"], result.Session.Participants.Select(p => p.Pseudonym));
        var utterance = Assert.Single(result.Session.Utterances);
        Assert.Equal("P7", utterance.Pseudonym);
        Assert.Equal("P3 agrees with P7.", utterance.Text);
        Assert.Equal("s1", result.Map.ParticipantId("P7"));
        Assert.True(result.Map.TryGetLabel("P3", out var label));
        Assert.Equal("Sam Ortiz", label);
    }

    [Fact]
    public void GivenPseudonyms_KeepTheUnknownSpeakerAtP0()
    {
        var session = CreateSession("Hello.") with
        {
            Participants =
            [
                new Participant("s1", "Dana Lee", "P4", ConversationRole.Unknown),
                new Participant(Participant.UnknownSpeakerId, "Unknown speaker", "P0", ConversationRole.Unknown),
            ],
        };

        var result = Redactor.Redact(session);

        Assert.Equal(["P0", "P4"], result.Session.Participants.Select(p => p.Pseudonym));
    }

    [Fact]
    public void OtherNames_AreScrubbedLikeTheLabel()
    {
        // The label is not a name, but the coach linked it to Dana Lee (people new "Speaker 2" --name "Dana Lee").
        var session = CreateSession("Thanks Dana, and LEE too. Sam agrees.", "Speaker 2", "Sam Ortiz");
        var otherNames = new Dictionary<string, IReadOnlyList<string>> { ["s1"] = ["Dana Lee", "D. Lee"] };

        var text = Redactor.Redact(session, otherNames).Session.Utterances[0].Text;

        Assert.Equal("Thanks P1, and P1 too. P2 agrees.", text);
    }

    [Theory]
    // "Last, First": each part is scrubbed without its comma.
    [InlineData("Rivera, Bea", "Rivera and Bea agree. RIVERA too.", "P1 and P1 agree. P1 too.")]
    // Punctuation at a part's ends is dropped, so "Jr" and "Dr" match on their own.
    [InlineData("Dr. Sam Ortiz-Lee Jr.", "Ortiz and Lee, Jr, and Dr were there.", "P1 and P1, P1, and P1 were there.")]
    // Single letters are never names: "D." and "J" leave "Plan D." and "J" alone.
    [InlineData("D. Lee", "Plan D. works for Lee.", "Plan D. works for P1.")]
    [InlineData("J", "Option J is fine.", "Option J is fine.")]
    public void OtherNames_PartsLosePunctuationAndSingleLettersAreSkipped(string otherName, string text, string expected)
    {
        var session = CreateSession(text, "Speaker 1", "Sam Ortiz") with
        {
            Participants =
            [
                new Participant("s1", "Speaker 1", null, ConversationRole.Unknown),
                new Participant("s2", "Unrelated Person", null, ConversationRole.Unknown),
            ],
        };
        var otherNames = new Dictionary<string, IReadOnlyList<string>> { ["s1"] = [otherName] };

        Assert.Equal(expected, Redactor.Redact(session, otherNames).Session.Utterances[0].Text);
    }

    // M4 Step 0: workspace people who didn't speak still get their names scrubbed, to their own workspace pseudonym.
    private static Session Speakers(string text) => CreateSession(text) with
    {
        Participants =
        [
            new Participant("s1", "Dana Lee", "P1", ConversationRole.Unknown),
            new Participant("s2", "Sam Ortiz", "P2", ConversationRole.Unknown),
        ],
    };

    private static readonly AbsentPerson Priya = new("P3", "Priya Nair", ["Priya Nair", "P. Nair", "Speaker 4"]);
    private static readonly AbsentPerson DanaRuiz = new("P4", "Dana Ruiz", ["Dana Ruiz"]);
    private static readonly AbsentPerson Zoe = new("P5", "Zoë Müller", ["Zoë Müller"]);

    private static string RedactWithAbsent(string text, params AbsentPerson[] absent) =>
        Redactor.Redact(Speakers(text), null, absent).Session.Utterances[0].Text;

    [Theory]
    [InlineData("Ask Priya Nair about it.", "Ask P3 about it.")]
    [InlineData("Ask Priya, or NAIR's team.", "Ask P3, or P3's team.")]
    [InlineData("Zoe Muller and Zoë agreed.", "P5 and P5 agreed.")]
    public void AbsentPeople_BecomeTheirWorkspacePseudonym(string text, string expected) =>
        Assert.Equal(expected, RedactWithAbsent(text, Priya, Zoe));

    [Fact]
    public void SharedNamePart_GoesToTheSpeaker_ButTheAbsentFullNameStaysTheirs()
    {
        // B1: "Dana" is the speaker Dana Lee; the absent Dana Ruiz is still recognised by her full name.
        Assert.Equal("P1 said P4 would join.", RedactWithAbsent("Dana said Dana Ruiz would join.", DanaRuiz));
    }

    [Fact]
    public void NamePartSharedByTwoAbsentPeople_IsAmbiguous()
    {
        var other = new AbsentPerson("P6", "Priya Shah", ["Priya Shah"]);

        Assert.Equal("[person] wrote to P3 and P6.", RedactWithAbsent("Priya wrote to Priya Nair and Priya Shah.", Priya, other));
    }

    [Fact]
    public void GenericAliasesOfAbsentPeople_AreNotScrubbed()
    {
        // C1: "Speaker 4" was once Priya's label, but "the speaker" in speech is just a word.
        Assert.Equal("The Speaker thanked P3.", RedactWithAbsent("The Speaker thanked Priya.", Priya));
    }

    [Fact]
    public void GenericLabelsAndAliasesOfSpeakers_AreNotScrubbed()
    {
        // A speaker labelled "Speaker 2" with a stored alias "Speaker 4": "Speaker" in speech is still just a word.
        var session = Speakers("The Speaker of the council agreed; turn on Speaker view.") with
        {
            Participants =
            [
                new Participant("s1", "Speaker 2", "P1", ConversationRole.Unknown),
                new Participant("s2", "Sam Ortiz", "P2", ConversationRole.Unknown),
            ],
        };
        var aliases = new Dictionary<string, IReadOnlyList<string>> { ["s1"] = ["Dana Lee", "Speaker 4"] };

        var text = Redactor.Redact(session, aliases, []).Session.Utterances[0].Text;

        Assert.Equal("The Speaker of the council agreed; turn on Speaker view.", text);
    }

    [Fact]
    public void AbsentPersonNamedOnlyByAGenericLabel_IsNotScrubbedEverywhere()
    {
        // Created with people new "Speaker 4" and no --name: their name is the label, which is an ordinary word here.
        var unnamed = new AbsentPerson("P3", "Speaker 4", ["Speaker 4"]);

        Assert.Equal("The Speaker thanked everyone.", RedactWithAbsent("The Speaker thanked everyone.", unnamed));
    }

    [Fact]
    public void AbsentPeople_AreNamedInTheLocalMapButAreNeverParticipants()
    {
        var result = Redactor.Redact(Speakers("Hi."), null, [Priya]);

        Assert.Equal(["P1", "P2"], result.Session.Participants.Select(p => p.Pseudonym));
        Assert.Null(result.Map.ParticipantId("P3"));
        Assert.True(result.Map.TryGetLabel("P3", out var label));
        Assert.Equal("Priya Nair", label);
        Assert.Equal("Builds on Priya Nair's plan.", result.Map.Reidentify("Builds on P3's plan."));
    }

    [Fact]
    public void AbsentPersonWhoIsAlsoASpeaker_IsTreatedAsTheSpeaker()
    {
        var dana = new AbsentPerson("P1", "Dana Lee", ["Dana Lee"]);

        Assert.Equal("P1 is here.", RedactWithAbsent("Dana Lee is here.", dana));
    }

    [Fact]
    public void OtherNames_SharedWithAnotherParticipant_BecomePerson()
    {
        var session = CreateSession("Dana said hi.", "Speaker 1", "Dana Ruiz");
        var otherNames = new Dictionary<string, IReadOnlyList<string>> { ["s1"] = ["Dana Lee"] };

        Assert.Equal("[person] said hi.", Redactor.Redact(session, otherNames).Session.Utterances[0].Text);
    }

    [Fact]
    public void OtherNames_NeverBecomeLabelsInTheMap()
    {
        var session = CreateSession("Hi.", "Speaker 2");
        var otherNames = new Dictionary<string, IReadOnlyList<string>> { ["s1"] = ["Dana Lee"] };

        var result = Redactor.Redact(session, otherNames);

        Assert.True(result.Map.TryGetLabel("P1", out var label));
        Assert.Equal("Speaker 2", label);
    }

    [Fact]
    public void SomePseudonymsGiven_Throws()
    {
        var session = CreateSession("Hi.") with
        {
            Participants =
            [
                new Participant("s1", "Dana Lee", "P4", ConversationRole.Unknown),
                new Participant("s2", "Sam Ortiz", null, ConversationRole.Unknown),
            ],
        };

        Assert.Throws<ArgumentException>(() => Redactor.Redact(session));
    }

    [Fact]
    public void TitleSourceAndWarnings_AreNotCarriedOver()
    {
        var json = JsonSerializer.Serialize(Redactor.Redact(CreateSession("Hi.")).Session);

        Assert.DoesNotContain("Title", json, StringComparison.Ordinal);
        Assert.DoesNotContain("dana-lee.vtt", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Warning", json, StringComparison.Ordinal);
    }
}
