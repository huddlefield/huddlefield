using System.Globalization;
using System.Text;
using Huddlefield.Core;

namespace Huddlefield.Evals;

/// <summary>
/// Renders <c>evals/selection/cases.md</c>: every case with its lines and gold, so the coach can review the set in one
/// place. Generated from the case files (<c>cases-md</c>); a test fails when it is out of date.
/// </summary>
internal static class CasesMarkdown
{
    public const string FileName = "cases.md";

    public static string Render(IReadOnlyList<(EvalCase Case, SelectionInput Input)> cases)
    {
        var md = new StringBuilder();
        md.Append("# Remedy-selection cases\n\n")
            .Append("Generated from `cases/*.json` by `dotnet run --project evals/Huddlefield.Evals -- cases-md`; don't edit by hand.\n")
            .Append("Synthetic meetings, pseudonyms only (rule 2). Gold: **best** = right as the first pick, ")
            .Append("*acceptable* = fine as a second pick, key lines = what the right remedy responds to.\n");
        foreach (var group in cases.GroupBy(c => c.Case.EntryId, StringComparer.Ordinal))
        {
            var input = group.First().Input;
            md.Append(CultureInfo.InvariantCulture, $"\n## {input.Entry.Name} (`{input.Entry.Id}`)\n\n{input.Entry.Description}\n\n");
            foreach (var remedy in input.Remedies)
            {
                md.Append(CultureInfo.InvariantCulture, $"- `{remedy.Id}` ({Snake(remedy.Audience.ToString())}): {remedy.Action}\n");
            }

            foreach (var (c, caseInput) in group)
            {
                md.Append(CultureInfo.InvariantCulture, $"\n### {c.Id}: {c.Title}\n\n");
                if (c.Tags.Count > 0)
                {
                    md.Append(CultureInfo.InvariantCulture, $"Tags: {string.Join(", ", c.Tags)}. ");
                }

                md.Append(CultureInfo.InvariantCulture, $"People: {string.Join(", ", c.People.Select(p => $"{p.Pseudonym} ({Snake(p.Role.ToString())})"))}. ");
                if (c.Subject is not null)
                {
                    md.Append(CultureInfo.InvariantCulture, $"Subject: {c.Subject}. ");
                }

                var conditions = caseInput.Conditions.Zip(c.CurrentValues, (k, v) => string.Create(CultureInfo.InvariantCulture, $"{k.Measure} {Snake(k.Op.ToString())} {k.Threshold}: now {v}"));
                md.Append(CultureInfo.InvariantCulture, $"{string.Join("; ", conditions)}; matched {c.MatchedSessions} sessions in a row.\n\n");
                var key = c.Gold.KeyLines.ToHashSet(StringComparer.Ordinal);
                foreach (var line in caseInput.Evidence)
                {
                    md.Append(CultureInfo.InvariantCulture, $"- {(key.Contains(line.Id) ? "**" + line.Id + "**" : line.Id)} {line.Speaker}: {line.Text.Replace("\n", " ", StringComparison.Ordinal)}\n");
                }

                md.Append(CultureInfo.InvariantCulture, $"\nGold: best **{string.Join(", ", c.Gold.Best)}**")
                    .Append(c.Gold.Acceptable.Count > 0 ? $"; acceptable *{string.Join(", ", c.Gold.Acceptable)}*" : "; nothing else acceptable")
                    .Append(CultureInfo.InvariantCulture, $"; key lines {string.Join(", ", c.Gold.KeyLines)}.\n")
                    .Append(CultureInfo.InvariantCulture, $"Why: {c.Gold.Why}\n");
            }
        }

        return md.ToString();
    }

    private static string Snake(string name) => System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(name);
}
