using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Huddlefield.Core;

namespace Huddlefield.Ingest;

/// <summary>
/// Reads WebVTT transcripts (Teams, Zoom, Meet exports) into a normalized <see cref="Session"/>.
/// Speakers come from <c>&lt;v Name&gt;</c> voice tags; cues without one go to an "Unknown speaker"
/// participant and produce an adapter warning.
/// </summary>
public static partial class VttAdapter
{
    private const string UnknownSpeakerId = Participant.UnknownSpeakerId;
    private const string UnknownSpeakerLabel = "Unknown speaker";

    public static async Task<Session> ReadAsync(string path, CancellationToken cancellationToken)
    {
        var content = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        return Parse(content, path);
    }

    public static Session Parse(string vttContent, string source)
    {
        ArgumentNullException.ThrowIfNull(vttContent);

        var lines = vttContent.TrimStart('﻿').ReplaceLineEndings("\n").Split('\n');
        if (!IsHeader(lines[0]))
        {
            throw new FormatException("Not a WebVTT file: the first line must start with 'WEBVTT'.");
        }

        var participants = new List<Participant>();
        var participantIdsByLabel = new Dictionary<string, string>(StringComparer.Ordinal);
        var utterances = new List<Utterance>();
        var warnings = new List<string>();

        // Blocks are separated by blank lines; the first block is the header.
        foreach (var block in SplitBlocks(lines).Skip(1))
        {
            if (block[0].StartsWith("NOTE", StringComparison.Ordinal)
                || block[0].StartsWith("STYLE", StringComparison.Ordinal)
                || block[0].StartsWith("REGION", StringComparison.Ordinal))
            {
                continue;
            }

            // A cue is an optional id line, a timing line, then text lines.
            var timingIndex = block.FindIndex(line => line.Contains("-->", StringComparison.Ordinal));
            if (timingIndex is < 0 or > 1)
            {
                warnings.Add($"Skipped a block that is not a cue: '{block[0]}'.");
                continue;
            }

            var timingLine = block[timingIndex];
            if (!TryParseTiming(timingLine, out var start, out var end, out var startText))
            {
                warnings.Add($"Skipped a cue with an unreadable timing line: '{timingLine}'.");
                continue;
            }

            var rawText = string.Join(' ', block.Skip(timingIndex + 1));
            var voiceTags = VoiceTag().Matches(rawText);
            var speaker = voiceTags.Count > 0 ? voiceTags[0].Groups["name"].Value.Trim() : null;
            if (voiceTags.Count > 1)
            {
                warnings.Add($"Cue at {startText} has several speaker tags; attributed to the first, '{speaker}'.");
            }

            var text = CleanText(rawText);
            if (text.Length == 0)
            {
                warnings.Add($"Skipped an empty cue at {startText}.");
                continue;
            }

            string participantId;
            if (speaker is null)
            {
                participantId = UnknownSpeakerId;
                if (!participants.Exists(p => p.Id == UnknownSpeakerId))
                {
                    participants.Add(new Participant(UnknownSpeakerId, UnknownSpeakerLabel, null, ConversationRole.Unknown));
                }

                warnings.Add($"Cue at {startText} has no speaker tag; attributed to '{UnknownSpeakerLabel}'.");
            }
            else if (!participantIdsByLabel.TryGetValue(speaker, out participantId!))
            {
                participantId = $"s{participantIdsByLabel.Count + 1}";
                participantIdsByLabel.Add(speaker, participantId);
                participants.Add(new Participant(participantId, speaker, null, ConversationRole.Unknown));
            }

            // Overlap: this cue starts before the previous speaker's cue has ended.
            var previous = utterances.Count > 0 ? utterances[^1] : null;
            var overlap = previous is { EndSeconds: { } previousEnd }
                && previous.ParticipantId != participantId
                && start < previousEnd;

            var id = $"u{(utterances.Count + 1).ToString("D4", CultureInfo.InvariantCulture)}";
            utterances.Add(new Utterance(id, participantId, start, end, text, overlap));
        }

        return new Session(
            Id: Path.GetFileNameWithoutExtension(source),
            Title: null,
            StartTime: null,
            Source: source,
            Language: null,
            Participants: participants,
            Utterances: utterances,
            AdapterWarnings: warnings);
    }

    private static bool IsHeader(string line) =>
        line.StartsWith("WEBVTT", StringComparison.Ordinal)
        && (line.Length == 6 || line[6] is ' ' or '\t');

    private static IEnumerable<List<string>> SplitBlocks(string[] lines)
    {
        var block = new List<string>();
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                if (block.Count > 0)
                {
                    yield return block;
                    block = [];
                }
            }
            else
            {
                block.Add(line.Trim());
            }
        }

        if (block.Count > 0)
        {
            yield return block;
        }
    }

    private static bool TryParseTiming(string line, out double start, out double end, out string startText)
    {
        var parts = line.Split("-->", 2, StringSplitOptions.TrimEntries);
        startText = parts[0];
        end = 0;
        // Cue settings (align:start …) may follow the end timestamp.
        var endText = parts[1].Split([' ', '\t'], 2)[0];
        return TryParseTimestamp(startText, out start) && TryParseTimestamp(endText, out end);
    }

    private static bool TryParseTimestamp(string text, out double seconds)
    {
        seconds = 0;
        var match = Timestamp().Match(text);
        if (!match.Success)
        {
            return false;
        }

        var hours = match.Groups["h"].Success ? int.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture) : 0;
        var minutes = int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture);
        var wholeSeconds = int.Parse(match.Groups["s"].Value, CultureInfo.InvariantCulture);
        var milliseconds = int.Parse(match.Groups["ms"].Value, CultureInfo.InvariantCulture);
        seconds = (hours * 3600) + (minutes * 60) + wholeSeconds + (milliseconds / 1000.0);
        return true;
    }

    private static string CleanText(string rawText)
    {
        var withoutTags = AnyTag().Replace(rawText, string.Empty);
        return Whitespace().Replace(WebUtility.HtmlDecode(withoutTags), " ").Trim();
    }

    [GeneratedRegex(@"<v(?:\.[^\s>]*)?\s+(?<name>[^>]+)>")]
    private static partial Regex VoiceTag();

    [GeneratedRegex(@"^(?:(?<h>\d{1,3}):)?(?<m>\d{2}):(?<s>\d{2})\.(?<ms>\d{3})$")]
    private static partial Regex Timestamp();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex AnyTag();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
