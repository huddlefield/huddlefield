using System.Text.Json;
using System.Text.RegularExpressions;
using Huddlefield.Core;

namespace Huddlefield.Llm.Tests;

/// <summary>
/// ADR 0017: shipped data names a framework's author only in the <c>framework</c> and <c>citation</c> fields, with a
/// non-affiliation note, and never uses the author's own pattern names.
/// </summary>
public partial class FrameworkNamesTests
{
    [GeneratedRegex(
        @"kantor|four[-_ ]player|structural[-_ ]dynamics|courteous[-_ ]compliance|point[-_ ]counterpoint|serial[-_ ]ignoring|disabled[-_ ]bystander",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OldName();

    public static TheoryData<string> ShippedFiles() =>
    [
        .. new[] { "lenses", "playbook", "synthesis" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, folder), "*", SearchOption.AllDirectories))
            .Select(file => Path.GetRelativePath(AppContext.BaseDirectory, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal),
    ];

    [Theory]
    [MemberData(nameof(ShippedFiles))]
    public void ShippedData_NamesTheAuthorOnlyInTheSource(string file)
    {
        Assert.DoesNotMatch(OldName(), file);
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, file));
        if (!file.EndsWith(".json", StringComparison.Ordinal))
        {
            Assert.DoesNotMatch(OldName(), text);
            return;
        }

        using var json = JsonDocument.Parse(text);
        Assert.All(Texts(json.RootElement), t => Assert.DoesNotMatch(OldName(), t));
    }

    [Theory]
    [InlineData("lenses/action-modes/lens.json")]
    [InlineData("playbook/unanswered-proposals.json")]
    [InlineData("playbook/untested-agreement.json")]
    public void SourceFields_CiteTheAuthorWithoutClaimingAffiliation(string file)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, file)));
        var source = json.RootElement.TryGetProperty("source", out var nested) ? nested : json.RootElement;

        var framework = source.GetProperty("framework").GetString();
        Assert.StartsWith("Action modes", framework, StringComparison.Ordinal);
        Assert.Contains("not affiliated with The Kantor Institute", framework, StringComparison.Ordinal);
        var citation = source.GetProperty("citation").GetString();
        Assert.StartsWith("Kantor, D. (2012).", citation, StringComparison.Ordinal);
        Assert.EndsWith("Not affiliated with or endorsed by The Kantor Institute.", citation, StringComparison.Ordinal);
    }

    [Fact]
    public void Detectors_UseNeutralNames() =>
        Assert.All(PatternDetectors.All, d => Assert.DoesNotMatch(OldName(), $"{d.Id} {d.Name}"));

    // Every property name and string value, except the two fields that cite the source.
    private static IEnumerable<string> Texts(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject()
            .Where(p => !(p.Name is "framework" or "citation" && p.Value.ValueKind == JsonValueKind.String))
            .SelectMany(p => Texts(p.Value).Prepend(p.Name)),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(Texts),
        JsonValueKind.String => [element.GetString()!],
        _ => [],
    };
}
