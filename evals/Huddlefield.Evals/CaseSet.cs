using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Huddlefield.Core;

namespace Huddlefield.Evals;

/// <summary>
/// Reads the selection cases (one file per playbook entry, named after it) and checks each against the real entry and
/// <see cref="RemedySelection"/>'s limits, so a case can't drift from what production sends and a broken case stops
/// before any paid call.
/// </summary>
internal static partial class CaseSet
{
    public const string CasesFolder = "cases";

    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
        WriteIndented = false,
    };

    [GeneratedRegex(@"^[a-z]{2}-\d{2}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CaseIdPattern();

    [GeneratedRegex(@"^u\d{4}\z", RegexOptions.CultureInvariant)]
    private static partial Regex LineIdPattern();

    [GeneratedRegex(@"^P\d+\z", RegexOptions.CultureInvariant)]
    private static partial Regex PseudonymPattern();

    /// <summary>Every case under <paramref name="selectionFolder"/>/cases, in file and then file order, with its input.</summary>
    /// <exception cref="InvalidDataException">A file can't be read or a case breaks a check; the message lists them all.</exception>
    public static IReadOnlyList<(EvalCase Case, SelectionInput Input)> Load(string selectionFolder, IReadOnlyList<PlaybookEntry> entries)
    {
        var folder = Path.Combine(selectionFolder, CasesFolder);
        var cases = new List<EvalCase>();
        foreach (var path in Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.Ordinal))
        {
            var entryId = Path.GetFileNameWithoutExtension(path);
            CaseFile? file;
            try
            {
                file = JsonSerializer.Deserialize<CaseFile>(File.ReadAllText(path), Json);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"{path}: not a valid case file: {ex.Message}", ex);
            }

            cases.AddRange((file?.Cases ?? []).Select(c => c with { EntryId = entryId }));
        }

        var problems = new List<string>();
        foreach (var duplicate in cases.GroupBy(c => c.Id, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            problems.Add($"case id '{duplicate.Key}' is used more than once");
        }

        var byId = entries.ToDictionary(e => e.Id, StringComparer.Ordinal);
        foreach (var c in cases)
        {
            problems.AddRange(byId.TryGetValue(c.EntryId, out var entry)
                ? Problems(c, entry).Select(p => $"{c.Id}: {p}")
                : [$"{c.Id}: no playbook entry '{c.EntryId}'"]);
        }

        if (cases.Count == 0)
        {
            problems.Add($"no cases in {folder}");
        }

        return problems.Count > 0
            ? throw new InvalidDataException("The selection cases are invalid:\n- " + string.Join("\n- ", problems))
            : [.. cases.Select(c => (c, Input(c, byId[c.EntryId])))];
    }

    /// <summary>The input the selection call sees for a case: the real entry and remedies, the case's meeting.</summary>
    public static SelectionInput Input(EvalCase c, PlaybookEntry entry) => new(
        new SelectionEntry(entry.Id, entry.Name, entry.Description, entry.Framework),
        entry.Remedies, c.Subject, c.People, RemedySelection.Conditions(entry.Trigger), c.MatchedSessions, c.CurrentValues, c.Evidence);

    /// <summary>What is wrong with a case against its entry; empty when nothing is.</summary>
    internal static IEnumerable<string> Problems(EvalCase c, PlaybookEntry entry)
    {
        // Deserialization leaves a missing list or string null whatever the annotations say.
        if (c.Id is null || c.Title is null || c.Tags is null || c.People is null || c.CurrentValues is null
            || c.Evidence is null || c.Gold?.Best is null || c.Gold.Acceptable is null || c.Gold.KeyLines is null || c.Gold.Why is null)
        {
            yield return "a field is missing";
            yield break;
        }

        if (!CaseIdPattern().IsMatch(c.Id))
        {
            yield return "the id must look like ab-01";
        }

        if (string.IsNullOrWhiteSpace(c.Title) || string.IsNullOrWhiteSpace(c.Gold.Why))
        {
            yield return "the title and gold.why must not be empty";
        }

        var people = c.People.Select(p => p.Pseudonym).ToList();
        if (people.Count == 0 || people.Any(p => p is null || !PseudonymPattern().IsMatch(p)) || people.Distinct(StringComparer.Ordinal).Count() != people.Count)
        {
            yield return "people must be distinct pseudonyms P1, P2…";
        }

        var trigger = entry.Trigger;
        if ((trigger.Person is null) != (c.Subject is null))
        {
            yield return "a person entry needs a subject and a group entry has none";
        }
        else if (c.Subject is not null && !people.Contains(c.Subject, StringComparer.Ordinal))
        {
            yield return $"the subject {c.Subject} is not in people";
        }

        foreach (var problem in ConditionProblems(c, trigger))
        {
            yield return problem;
        }

        var ids = c.Evidence.Select(l => l.Id).ToList();
        if (ids.Count == 0 || ids.Any(id => id is null || !LineIdPattern().IsMatch(id)))
        {
            yield return "evidence ids must look like u0001";
        }
        else if (!ids.SequenceEqual(ids.Order(StringComparer.Ordinal).Distinct(StringComparer.Ordinal), StringComparer.Ordinal))
        {
            yield return "evidence ids must be distinct and in transcript order";
        }

        if (c.Evidence.FirstOrDefault(l => !people.Contains(l.Speaker, StringComparer.Ordinal) || string.IsNullOrWhiteSpace(l.Text)) is { } bad)
        {
            yield return $"line {bad.Id} needs text and a speaker in people";
        }

        // A group entry's lines are bounded by its patterns; a person entry's also depend on how many lines each finding
        // cites, so only the group bound is checked.
        if (trigger.Group is { } group && ids.Count > group.Patterns.Count * RemedySelection.MaxPatterns * RemedySelection.MaxLinesPerPattern)
        {
            yield return $"{ids.Count} lines is more than production sends for {group.Patterns.Count} pattern(s)";
        }

        var remedies = entry.Remedies.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var gold = c.Gold;
        if (gold.Best.Count == 0 || gold.KeyLines.Count == 0)
        {
            yield return "gold needs at least one best remedy and one key line";
        }

        if (gold.Best.Concat(gold.Acceptable).FirstOrDefault(id => !remedies.Contains(id)) is { } unknown)
        {
            yield return $"gold remedy '{unknown}' is not in the entry";
        }

        if (gold.Best.Intersect(gold.Acceptable, StringComparer.Ordinal).Any())
        {
            yield return "a remedy is both best and acceptable";
        }

        if (gold.KeyLines.FirstOrDefault(id => !ids.Contains(id, StringComparer.Ordinal)) is { } missing)
        {
            yield return $"gold key line '{missing}' is not in the evidence";
        }
    }

    // The conditions themselves come from the entry (RemedySelection.Conditions); the case gives this meeting's values.
    private static IEnumerable<string> ConditionProblems(EvalCase c, PlaybookTrigger trigger)
    {
        var conditions = RemedySelection.Conditions(trigger);
        if (c.CurrentValues.Count != conditions.Count)
        {
            yield return string.Create(CultureInfo.InvariantCulture,
                $"current_values needs one value per trigger condition ({string.Join("; ", conditions.Select(k => k.Measure))})");
        }

        if (c.CurrentValues.Any(v => v != Math.Round(v, 3)))
        {
            yield return "current_values must have at most 3 decimals, as production rounds them";
        }

        if (c.MatchedSessions < trigger.Sessions)
        {
            yield return $"matched_sessions must be at least the trigger's {trigger.Sessions}";
        }
    }

    private sealed record CaseFile(IReadOnlyList<EvalCase>? Cases);
}
