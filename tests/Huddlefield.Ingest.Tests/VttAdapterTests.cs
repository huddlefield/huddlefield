using Huddlefield.Core;

namespace Huddlefield.Ingest.Tests;

public class VttAdapterTests
{
    private static readonly string SamplePath = Path.Combine(AppContext.BaseDirectory, "samples", "team-sync.vtt");

    private static Task<Session> ReadSampleAsync() =>
        VttAdapter.ReadAsync(SamplePath, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Sample_HasThreeParticipantsInOrderOfFirstAppearance()
    {
        var session = await ReadSampleAsync();

        Assert.Equal(new[] { "Dana Lee", "Sam Ortiz", "Priya Nair" }, session.Participants.Select(p => p.DisplayLabel));
        Assert.All(session.Participants, p => Assert.Equal(ConversationRole.Unknown, p.Role));
        Assert.All(session.Participants, p => Assert.Null(p.Pseudonym));
    }

    [Theory]
    [InlineData(0, "u0001", "Dana Lee", 1.0, 9.5, "OK, let's start.")]
    [InlineData(1, "u0002", "Sam Ortiz", 10.0, 13.2, "Friday works for me.")]
    [InlineData(2, "u0003", "Priya Nair", 13.8, 21.0, "I'm worried about the budget export.")]
    [InlineData(3, "u0004", "Dana Lee", 20.4, 26.0, "Let's take that offline.")]
    [InlineData(4, "u0005", "Sam Ortiz", 26.5, 28.9, "Sure, I can do that.")]
    [InlineData(5, "u0006", "Dana Lee", 29.5, 37.8, "Great. Any other risks")]
    [InlineData(6, "u0007", "Priya Nair", 38.4, 47.0, "Just the export.")]
    [InlineData(7, "u0008", "Sam Ortiz", 47.5, 55.0, "That's a good point.")]
    [InlineData(8, "u0009", "Dana Lee", 55.6, 62.0, "Fine. Sam runs the test tomorrow")]
    [InlineData(9, "u0010", "Priya Nair", 62.5, 65.0, "No, that covers it. Thanks.")]
    public async Task Sample_UtterancesHaveIdSpeakerTimingAndText(
        int index, string id, string speaker, double start, double end, string textStart)
    {
        var session = await ReadSampleAsync();

        Assert.Equal(10, session.Utterances.Count);
        var utterance = session.Utterances[index];
        Assert.Equal(id, utterance.Id);
        Assert.Equal(speaker, session.Participants.Single(p => p.Id == utterance.ParticipantId).DisplayLabel);
        Assert.Equal(start, utterance.StartSeconds!.Value, precision: 3);
        Assert.Equal(end, utterance.EndSeconds!.Value, precision: 3);
        Assert.StartsWith(textStart, utterance.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("<", utterance.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sample_OnlyDanaCuttingInOnPriyaIsMarkedOverlap()
    {
        // u0003 Priya 13.8–21.0s, u0004 Dana starts at 20.4s: the only cue starting before the previous one ends.
        var session = await ReadSampleAsync();

        Assert.Equal(new[] { "u0004" }, session.Utterances.Where(u => u.Overlap).Select(u => u.Id));
    }

    [Fact]
    public async Task Sample_IsValidAndHasNoWarnings()
    {
        var session = await ReadSampleAsync();

        Assert.Empty(SessionValidator.Validate(session));
        Assert.Empty(session.AdapterWarnings);
        Assert.Equal(SamplePath, session.Source);
    }

    [Fact]
    public void CueWithoutSpeakerTag_IsAttributedToUnknownSpeakerWithWarning()
    {
        const string vtt = """
            WEBVTT

            00:00:01.000 --> 00:00:03.000
            <v Dana Lee>Hello.

            00:00:04.000 --> 00:00:06.000
            Who said this?
            """;

        var session = VttAdapter.Parse(vtt, "inline");

        Assert.Equal(new[] { "Dana Lee", "Unknown speaker" }, session.Participants.Select(p => p.DisplayLabel));
        var untagged = session.Utterances[1];
        Assert.Equal("u0002", untagged.Id);
        Assert.Equal("Who said this?", untagged.Text);
        Assert.Equal("Unknown speaker", session.Participants.Single(p => p.Id == untagged.ParticipantId).DisplayLabel);
        var warning = Assert.Single(session.AdapterWarnings);
        Assert.Contains("00:00:04.000", warning, StringComparison.Ordinal);
        Assert.Empty(SessionValidator.Validate(session));
    }

    [Fact]
    public void SeveralUntaggedCues_ShareOneUnknownSpeaker()
    {
        const string vtt = """
            WEBVTT

            00:00:01.000 --> 00:00:02.000
            First.

            00:00:03.000 --> 00:00:04.000
            Second.
            """;

        var session = VttAdapter.Parse(vtt, "inline");

        var participant = Assert.Single(session.Participants);
        Assert.Equal("Unknown speaker", participant.DisplayLabel);
        Assert.Equal(2, session.AdapterWarnings.Count);
    }

    [Fact]
    public void RealWorldCueDetails_AreHandled()
    {
        // Cue id line, cue settings, short mm:ss.ttt timestamps, multi-line text, styling tags,
        // entities, CRLF line endings and a STYLE block.
        var vtt = string.Join("\r\n",
            "WEBVTT",
            "",
            "STYLE",
            "::cue { color: yellow }",
            "",
            "3f2a-1",
            "01:02.500 --> 01:04.000 align:start position:10%",
            "<v Sam Ortiz><b>Budget</b> &amp; scope",
            "need a second look.</v>",
            "");

        var session = VttAdapter.Parse(vtt, "inline");

        var utterance = Assert.Single(session.Utterances);
        Assert.Equal(62.5, utterance.StartSeconds!.Value, precision: 3);
        Assert.Equal(64.0, utterance.EndSeconds!.Value, precision: 3);
        Assert.Equal("Budget & scope need a second look.", utterance.Text);
        Assert.Equal("Sam Ortiz", Assert.Single(session.Participants).DisplayLabel);
    }

    [Fact]
    public void UnusableBlocks_AreSkippedWithWarnings()
    {
        const string vtt = """
            WEBVTT

            NOTE a comment

            REGION
            id:left

            just some stray text

            00:00:01.000 --> later
            <v Dana Lee>Bad timing.

            99999999999:00:01.000 --> 00:00:02.000
            <v Dana Lee>Hours too long.

            00:00:03.000 --> 00:00:04.000
            <v Dana Lee><i></i>

            00:00:05.000 --> 00:00:06.000
            <v Dana Lee>Kept.
            """;

        var session = VttAdapter.Parse(vtt, "inline");

        var utterance = Assert.Single(session.Utterances);
        Assert.Equal("Kept.", utterance.Text);
        Assert.Equal(4, session.AdapterWarnings.Count);
        Assert.Contains(session.AdapterWarnings, w => w.Contains("not a cue", StringComparison.Ordinal));
        Assert.Contains(session.AdapterWarnings, w => w.Contains("-> later", StringComparison.Ordinal));
        Assert.Contains(session.AdapterWarnings, w => w.Contains("99999999999", StringComparison.Ordinal));
        Assert.Contains(session.AdapterWarnings, w => w.Contains("empty cue at 00:00:03.000", StringComparison.Ordinal));
    }

    [Fact]
    public void CueWithSeveralSpeakerTags_GoesToFirstSpeakerWithWarning()
    {
        const string vtt = """
            WEBVTT

            00:00:01.000 --> 00:00:03.000
            <v Dana Lee>Ready?</v> <v Sam Ortiz>Yes.</v>
            """;

        var session = VttAdapter.Parse(vtt, "inline");

        Assert.Equal("Dana Lee", Assert.Single(session.Participants).DisplayLabel);
        Assert.Equal("Ready? Yes.", Assert.Single(session.Utterances).Text);
        var warning = Assert.Single(session.AdapterWarnings);
        Assert.Contains("several speaker tags", warning, StringComparison.Ordinal);
    }

    // M8 Step 5: the long sample is the one transcript that goes through lens chunking (more than 150 utterances).
    [Fact]
    public async Task LongSample_ParsesCleanlyWithFourSpeakersAndItsInterruptions()
    {
        var session = await VttAdapter.ReadAsync(
            Path.Combine(AppContext.BaseDirectory, "samples", "team-planning-long.vtt"), TestContext.Current.CancellationToken);

        Assert.Equal(new[] { "Dana Lee", "Sam Ortiz", "Kai Moreno", "Priya Nair" }, session.Participants.Select(p => p.DisplayLabel));
        Assert.Equal(323, session.Utterances.Count);
        Assert.Equal(4, session.Utterances.Count(u => u.Overlap));
        Assert.Empty(session.AdapterWarnings);
    }

    [Fact]
    public void ContentWithoutWebVttHeader_Throws()
    {
        Assert.Throws<FormatException>(() => VttAdapter.Parse("00:00:01.000 --> 00:00:02.000\nHi", "inline"));
    }
}
