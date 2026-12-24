using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Huddlefield.Core;

namespace Huddlefield.Llm;

/// <summary>
/// Reads the <c>playbook/</c> folder (ADR 0012): every top-level <c>&lt;id&gt;.json</c> beside
/// <c>entry.schema.json</c> becomes a <see cref="PlaybookEntry"/>, and a broken entry is refused at load, before any
/// model call. Subfolders (<c>selection/</c>) are not entries.
/// </summary>
/// <remarks>
/// Entries may contain comments and trailing commas. Each is checked against <c>playbook/entry.schema.json</c>
/// (embedded here), then in code for what the schema can't say: the id's form and file name, exactly one trigger
/// subject, one condition per measure, unique remedy ids, lens codes and pattern ids against the given lenses (so a
/// misspelt trigger fails loudly instead of never firing), a success check that measures one of the trigger's
/// conditions with a target past its threshold, and rule 4 wording. Ids equal file names and are lowercase, so two
/// entries can't share one.
/// </remarks>
public static partial class PlaybookLoader
{
    public const string SchemaFile = "entry.schema.json";

    // Static initializers run in textual order: the text must be read before it is parsed.
    internal static string EntrySchemaText { get; } = CheckedJson.ReadEmbedded("Huddlefield.Llm.playbook.entry.schema.json", "The playbook entry schema");

    private static readonly JsonElement EntrySchema = CheckedJson.ParseSchema(EntrySchemaText);

    // The schema's enums limit the names; the maps fail loudly if the two ever drift apart.
    private static readonly Dictionary<string, TriggerMetric> MetricNames =
        Enum.GetValues<TriggerMetric>().ToDictionary(TriggerMetricNames.Of, StringComparer.Ordinal);

    private static readonly Dictionary<string, ConditionOp> OpNames = new(StringComparer.Ordinal)
    {
        ["at_least"] = ConditionOp.AtLeast,
        ["at_most"] = ConditionOp.AtMost,
    };

    private static readonly Dictionary<string, RemedyAudience> AudienceNames = new(StringComparer.Ordinal)
    {
        ["facilitator"] = RemedyAudience.Facilitator,
        ["team"] = RemedyAudience.Team,
        ["person"] = RemedyAudience.Person,
    };

    private static readonly Dictionary<string, CheckDirection> DirectionNames = new(StringComparer.Ordinal)
    {
        ["increase"] = CheckDirection.Increase,
        ["decrease"] = CheckDirection.Decrease,
    };

    /// <param name="folder">The playbook folder.</param>
    /// <param name="lenses">The lenses triggers and checks may name; a pattern counts only if one of them opts into it.</param>
    /// <returns>Every entry, in id order.</returns>
    /// <exception cref="InvalidDataException">The folder or an entry is invalid; the message names the file and why.</exception>
    public static IReadOnlyList<PlaybookEntry> Load(string folder, IReadOnlyCollection<LensDefinition> lenses)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(lenses);
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Directory.Exists(path))
        {
            throw new InvalidDataException($"Playbook '{path}': folder not found.");
        }

        var files = Directory.EnumerateFiles(path, "*.json", SearchOption.TopDirectoryOnly)
            .Where(f => !string.Equals(Path.GetFileName(f), SchemaFile, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (files.Count == 0)
        {
            throw new InvalidDataException($"Playbook '{path}': no entries (playbook/<id>.json).");
        }

        return [.. files.Select(f => LoadEntry(f, lenses)).OrderBy(e => e.Id, StringComparer.Ordinal)];
    }

    private static PlaybookEntry LoadEntry(string file, IReadOnlyCollection<LensDefinition> lenses)
    {
        var read = CheckedJson.Read(File.ReadAllText(file), EntrySchema, Path.GetFileName(file), "the playbook entry schema");
        if (read.Problem is { } problem)
        {
            throw Invalid(file, problem);
        }

        var entry = read.Value;
        var version = Whole(file, entry, "version", "version");
        var id = entry.GetProperty("id").GetString()!;
        CheckId(file, "id", id);
        var fileName = Path.GetFileNameWithoutExtension(file);
        if (!string.Equals(id, fileName, StringComparison.Ordinal))
        {
            throw Invalid(file, $"id '{id}' does not match the file name '{fileName}'");
        }

        var name = Worded(file, entry, "name");
        var description = Worded(file, entry, "description");
        var source = entry.GetProperty("source");
        var trigger = ReadTrigger(file, entry.GetProperty("trigger"), lenses);

        // The citation is not wording-checked: it quotes a published title, such as a journal of personality psychology.
        return new PlaybookEntry(
            id,
            version,
            name,
            description,
            Worded(file, source, "framework", "source.framework"),
            source.GetProperty("citation").GetString()!,
            trigger,
            ReadRemedies(file, entry.GetProperty("remedies"), trigger.Person is not null),
            ReadCheck(file, entry.GetProperty("success_check"), trigger));
    }

    private static PlaybookTrigger ReadTrigger(string file, JsonElement trigger, IReadOnlyCollection<LensDefinition> lenses)
    {
        var sessions = Whole(file, trigger, "sessions", "trigger.sessions");
        var hasPerson = trigger.TryGetProperty("person", out var person);
        var hasGroup = trigger.TryGetProperty("group", out var group);
        if (hasPerson == hasGroup)
        {
            throw Invalid(file, "trigger needs exactly one of person and group");
        }

        if (hasGroup)
        {
            List<PatternCondition> patterns =
            [
                .. group.GetProperty("patterns").EnumerateArray().Select((c, i) =>
                {
                    var detector = c.GetProperty("detector").GetString()!;
                    CheckPattern(file, "trigger", detector, lenses);
                    return new PatternCondition(detector, Whole(file, c, "min_count", $"trigger.group.patterns[{i}].min_count"));
                }),
            ];
            Once(file, "trigger: pattern", patterns.Select(p => p.Detector));
            return new PlaybookTrigger(sessions, null, new GroupConditions(patterns));
        }

        List<MetricCondition> metrics = person.TryGetProperty("metrics", out var m)
            ?
            [
                .. m.EnumerateArray().Select(c => new MetricCondition(
                    MetricNames[c.GetProperty("metric").GetString()!], OpNames[c.GetProperty("op").GetString()!], c.GetProperty("value").GetDouble())),
            ]
            : [];
        List<LensCodeCondition> codes = person.TryGetProperty("lens_codes", out var lc)
            ?
            [
                .. lc.EnumerateArray().Select((c, i) =>
                {
                    var (lens, code) = (c.GetProperty("lens").GetString()!, c.GetProperty("code").GetString()!);
                    CheckCode(file, "trigger", lens, code, lenses);
                    return new LensCodeCondition(
                        lens, code, OpNames[c.GetProperty("op").GetString()!], c.GetProperty("share").GetDouble(),
                        Whole(file, c, "min_acts", $"trigger.person.lens_codes[{i}].min_acts"));
                }),
            ]
            : [];
        if (metrics.Count + codes.Count == 0)
        {
            throw Invalid(file, "trigger.person needs at least one metric or lens code");
        }

        // One condition per measure: two could contradict each other (at least 0.6 and at most 0.4) and never fire.
        Once(file, "trigger: metric", metrics.Select(c => MetricNames.First(n => n.Value == c.Metric).Key));
        Once(file, "trigger: lens code", codes.Select(c => $"{c.Lens}/{c.Code}"));
        return new PlaybookTrigger(sessions, new PersonConditions(metrics, codes), null);
    }

    private static List<Remedy> ReadRemedies(string file, JsonElement items, bool personal)
    {
        List<Remedy> remedies =
        [
            .. items.EnumerateArray().Select((r, i) => new Remedy(
                r.GetProperty("id").GetString()!,
                AudienceNames[r.GetProperty("audience").GetString()!],
                Worded(file, r, "action", $"remedies[{i}].action"))),
        ];
        foreach (var remedy in remedies)
        {
            CheckId(file, "remedy id", remedy.Id);
        }

        Once(file, "remedy id", remedies.Select(r => r.Id));

        if (!personal && remedies.FirstOrDefault(r => r.Audience == RemedyAudience.Person) is { } forPerson)
        {
            throw Invalid(file, $"remedy '{forPerson.Id}': audience person needs a person trigger");
        }

        return remedies;
    }

    private static SuccessCheck ReadCheck(string file, JsonElement check, PlaybookTrigger trigger)
    {
        string? Optional(string key) => check.TryGetProperty(key, out var value) ? value.GetString() : null;
        var (metric, lens, code, pattern) = (Optional("metric"), Optional("lens"), Optional("code"), Optional("pattern"));
        var measures = (metric is null ? 0 : 1) + (lens is null && code is null ? 0 : 1) + (pattern is null ? 0 : 1);
        if (measures != 1 || (lens is null) != (code is null))
        {
            throw Invalid(file, "success_check needs exactly one of metric, lens with code, or pattern");
        }

        var directionName = check.GetProperty("direction").GetString()!;
        var target = check.GetProperty("target").GetDouble();

        // The check measures one of the trigger's own conditions, so "improved" is about what triggered it, and the
        // look-back reuses that condition's minimum acts and evaluable sessions.
        ConditionOp op;
        double threshold;
        if (trigger.Person is { } person)
        {
            if (pattern is not null)
            {
                throw Invalid(file, "success_check: a person trigger is checked by a metric or a lens code");
            }

            if (metric is not null)
            {
                var condition = person.Metrics.FirstOrDefault(c => c.Metric == MetricNames[metric])
                    ?? throw Invalid(file, $"success_check: metric '{metric}' is not a condition of the trigger");
                (op, threshold) = (condition.Op, condition.Value);
            }
            else
            {
                var condition = person.LensCodes.FirstOrDefault(c => c.Lens == lens && c.Code == code)
                    ?? throw Invalid(file, $"success_check: lens code '{lens}/{code}' is not a condition of the trigger");
                (op, threshold) = (condition.Op, condition.Share);
                if (target > 1)
                {
                    throw Invalid(file, "success_check.target: a lens code share is at most 1");
                }
            }
        }
        else
        {
            if (pattern is null)
            {
                throw Invalid(file, "success_check: a group trigger is checked by a pattern");
            }

            // Pattern conditions are "at least" only: a partial store gives a lower bound (PatternCondition).
            var condition = trigger.Group!.Patterns.FirstOrDefault(c => c.Detector == pattern)
                ?? throw Invalid(file, $"success_check: pattern '{pattern}' is not a condition of the trigger");
            (op, threshold) = (ConditionOp.AtLeast, condition.MinCount);
        }

        // The trigger holds at its threshold (inclusive), so a met target lies strictly past it, the other way: a
        // session that meets the check can't meet the same condition again.
        var expected = op == ConditionOp.AtMost ? "increase" : "decrease";
        if (directionName != expected)
        {
            throw Invalid(file, $"success_check.direction must be '{expected}' for a trigger condition that is {OpNames.First(n => n.Value == op).Key}");
        }

        if (op == ConditionOp.AtMost ? target <= threshold : target >= threshold)
        {
            throw Invalid(file, string.Create(
                CultureInfo.InvariantCulture,
                $"success_check.target {target} must be {(op == ConditionOp.AtMost ? "above" : "below")} the trigger's threshold {threshold}"));
        }

        return new SuccessCheck(metric is null ? null : MetricNames[metric], lens, code, pattern, DirectionNames[directionName], target);
    }

    private static void Once(string file, string what, IEnumerable<string> keys)
    {
        if (keys.GroupBy(k => k, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } twice)
        {
            throw Invalid(file, $"{what} '{twice.Key}' is used more than once");
        }
    }

    private static void CheckCode(string file, string where, string lensId, string code, IReadOnlyCollection<LensDefinition> lenses)
    {
        var lens = lenses.FirstOrDefault(l => l.Id == lensId) ?? throw Invalid(file, $"{where}: unknown lens '{lensId}'");
        if (!lens.Codes.Contains(code, StringComparer.Ordinal))
        {
            throw Invalid(file, $"{where}: lens '{lensId}' has no code '{code}'");
        }
    }

    // A detector runs only on a lens that opts into it (ADR 0009); otherwise the pattern is never stored.
    private static void CheckPattern(string file, string where, string detector, IReadOnlyCollection<LensDefinition> lenses)
    {
        if (PatternDetectors.Find(detector) is null)
        {
            throw Invalid(file, $"{where}: unknown pattern '{detector}'");
        }

        if (!lenses.Any(l => l.Patterns.Contains(detector, StringComparer.Ordinal)))
        {
            throw Invalid(file, $"{where}: no loaded lens finds pattern '{detector}'");
        }
    }

    private static void CheckId(string file, string what, string id)
    {
        if (!IdForm().IsMatch(id))
        {
            throw Invalid(file, $"{what} '{id}' must be lowercase letters and digits joined by single hyphens");
        }
    }

    // Rule 4: entry text reaches the coach and the selection prompt, so it describes behaviour, never the person.
    private static string Worded(string file, JsonElement parent, string key, string? field = null)
    {
        var text = parent.GetProperty(key).GetString()!;
        return FindingWording.FirstDisallowed(text) is { } word
            ? throw Invalid(file, $"{field ?? key}: '{word}' describes a person, not behaviour (rule 4)")
            : text;
    }

    // The schema accepts 2.0 as an integer; read it as a whole number or refuse it.
    private static int Whole(string file, JsonElement parent, string key, string field) =>
        parent.GetProperty(key).TryGetInt32(out var value)
            ? value
            : throw Invalid(file, $"{field} must be a whole number such as 2, written without a decimal point");

    private static InvalidDataException Invalid(string file, string reason) => new($"Playbook entry '{file}': {reason}.");

    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex IdForm();
}
