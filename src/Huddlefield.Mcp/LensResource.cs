using System.Globalization;
using System.Text;
using Huddlefield.Core;

namespace Huddlefield.Mcp;

/// <summary>
/// <c>lens://&lt;id&gt;</c> (M6 Step 4, ADR 0013): what a lens's codes mean, so the coach's Claude can read
/// <c>get_findings</c>. Static lens data only: lens.json's metadata and the codes section of prompt.md, never the rest
/// of the prompt (its instructions are for the lens call, not for the coach's Claude). Public only for
/// <see cref="CodesSection"/>, which the CLI calls to note a lens that has no resource.
/// </summary>
public static class LensResource
{
    public const string Scheme = "lens://";

    /// <summary>
    /// The prompt's codes section: from the first top-level heading after <c># Role</c> up to the next one, with its
    /// heading lowered to <c>##</c> and line ends as <c>\n</c>. Lines inside code fences (<c>```</c> or <c>~~~</c>, any
    /// indent; a fence closes only with the same character, at least as long) are not headings. Null when there is no
    /// <c># Role</c>, no heading after it, or nothing under that heading.
    /// </summary>
    public static string? CodesSection(string prompt)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        var lines = prompt.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var headings = new List<int>();
        string? fence = null;
        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            var first = trimmed.FirstOrDefault();
            var marker = new string([.. trimmed.TakeWhile(c => c == first)]);
            if (marker.Length >= 3 && first is '`' or '~')
            {
                if (fence is null)
                {
                    fence = marker;
                }
                else if (first == fence[0] && marker.Length >= fence.Length && trimmed.Length == marker.Length)
                {
                    fence = null;
                }
            }
            else if (fence is null && lines[i].StartsWith("# ", StringComparison.Ordinal))
            {
                headings.Add(i);
            }
        }

        var role = headings.FindIndex(h => lines[h].Trim() == "# Role");
        if (role < 0 || role + 1 >= headings.Count)
        {
            return null;
        }

        var start = headings[role + 1];
        var end = role + 2 < headings.Count ? headings[role + 2] : lines.Count;
        var body = string.Join('\n', lines.Skip(start + 1).Take(end - start - 1)).Trim('\n', ' ');
        return body.Length == 0 ? null : $"#{lines[start]}\n{body}";
    }

    internal static string Uri(LensDefinition lens) => Scheme + lens.Id;

    internal static string Description(LensDefinition lens) =>
        $"What the {lens.Id} lens's codes mean ({lens.Framework}), its source and the consent its findings need. "
        + "Read it before interpreting this lens's codes or patterns from get_findings. Not about any meeting or person.";

    /// <summary>The resource text, or null when the prompt has no codes section (the lens then has no resource).</summary>
    internal static string? Render(LensDefinition lens)
    {
        if (CodesSection(lens.SystemPrompt) is not { } codes)
        {
            return null;
        }

        var text = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"# Lens {lens.Id}: {lens.Framework}\n\n")
            .Append(CultureInfo.InvariantCulture, $"Version {lens.Version}.")
            .Append(lens.Citation is { Length: > 0 } citation ? $" Source: {citation}" : "")
            .Append("\n\n")
            .Append(CultureInfo.InvariantCulture, $"Codes in get_findings: {string.Join(", ", lens.Codes.Select(c => $"`{c}`"))}. ")
            .Append("Each describes what an utterance does in the conversation, never what a person is like.\n\n");
        if (lens.Patterns.Count > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"Patterns this lens finds (get_findings `patterns`): {string.Join(", ", lens.Patterns.Select(p => $"`{p}`"))}.\n\n");
        }

        text.Append(CultureInfo.InvariantCulture,
                $"Consent: a finding is shown only while everyone in it grants `{ConsentNames.Of(lens.ConsentScope)}`; a pattern also needs `group`. ")
            .Append("Anything left out is counted, never named.\n\n")
            .Append(codes)
            .Append('\n');
        return text.ToString();
    }
}
