using System.Globalization;
using System.Text.RegularExpressions;

namespace Huddlefield.Cli;

/// <summary>
/// The versioned consent form templates, <c>consent-templates/v&lt;n&gt;.md</c>, shipped with the tool like the lenses.
/// A template is never changed once used: new wording is a new version, so every signed form names the text it signed.
/// </summary>
internal static partial class ConsentTemplates
{
    [GeneratedRegex(@"^v([1-9][0-9]*)\.md$", RegexOptions.CultureInvariant)]
    private static partial Regex FileName();

    /// <summary>Versions in the folder, oldest first (v1, v2…).</summary>
    public static IReadOnlyList<string> Versions(string root) =>
        !Directory.Exists(root)
            ? []
            : [.. Directory.EnumerateFiles(root)
                .Select(Path.GetFileName)
                .Select(name => FileName().Match(name!))
                .Where(m => m.Success)
                .OrderBy(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
                .Select(m => "v" + m.Groups[1].Value)];

    /// <summary>The form for one person: the template with its placeholders filled in.</summary>
    public static async Task<string> RenderAsync(
        string root, string version, string person, string team, CancellationToken cancellationToken)
    {
        var template = await File.ReadAllTextAsync(Path.Combine(root, version + ".md"), cancellationToken).ConfigureAwait(false);
        return template
            .Replace("{{person}}", person, StringComparison.Ordinal)
            .Replace("{{team}}", team, StringComparison.Ordinal)
            .Replace("{{version}}", version, StringComparison.Ordinal);
    }
}
