using System.Text.Json;
using System.Xml.Linq;

namespace Huddlefield.Mcp.Tests;

/// <summary>
/// The server's boundary (ADR 0013, CLAUDE.md layout): Core and Store only, so it can't call a model (Llm, Anthropic)
/// or read the pseudonym map (Privacy). The local hook catches only <c>using Anthropic</c>; this test catches a project
/// or package reference too (M6 close).
/// </summary>
public sealed class ServerReferencesTests
{
    [Fact]
    public void Project_ReferencesOnlyCoreStoreAndTheMcpSdk()
    {
        var project = XDocument.Load(Path.Combine(RepoRoot(), "src", "Huddlefield.Mcp", "Huddlefield.Mcp.csproj"));

        Assert.Equal(
            ["Huddlefield.Core.csproj", "Huddlefield.Store.csproj"],
            project.Descendants("ProjectReference").Select(r => Path.GetFileName(((string)r.Attribute("Include")!).Replace('\\', '/'))).Order(StringComparer.Ordinal));
        Assert.Equal(["ModelContextProtocol.Core"], project.Descendants("PackageReference").Select(r => (string)r.Attribute("Include")!));
    }

    [Fact]
    public void Assembly_LoadsNoOtherHuddlefieldProjectAndNoModelClient()
    {
        var names = typeof(HuddlefieldServer).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        Assert.All(names.Where(n => n.StartsWith("Huddlefield.", StringComparison.Ordinal)),
            n => Assert.Contains(n, new[] { "Huddlefield.Core", "Huddlefield.Store" }));
        // Microsoft.Extensions.AI.Abstractions comes with ModelContextProtocol.Core; it holds interfaces, not a client.
        Assert.DoesNotContain(names, n => n.StartsWith("Anthropic", StringComparison.Ordinal) || n == "Microsoft.Extensions.AI");
    }

    [Fact]
    public void Restore_BringsInNoModelClient()
    {
        // Covers Directory.Build.props and transitive packages, which the csproj check can't see.
        var assets = Path.Combine(RepoRoot(), "src", "Huddlefield.Mcp", "obj", "project.assets.json");
        using var json = JsonDocument.Parse(File.ReadAllText(assets));
        var libraries = json.RootElement.GetProperty("libraries").EnumerateObject().Select(l => l.Name.Split('/')[0]).ToList();

        Assert.Contains("ModelContextProtocol.Core", libraries);
        Assert.DoesNotContain(libraries, l => l.StartsWith("Anthropic", StringComparison.Ordinal)
            || l == "Microsoft.Extensions.AI" || l.StartsWith("Huddlefield.Llm", StringComparison.Ordinal)
            || l.StartsWith("Huddlefield.Privacy", StringComparison.Ordinal));
    }

    private static string RepoRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Huddlefield.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("Huddlefield.slnx not found above the test folder.");
    }
}
