using System.Globalization;
using System.Text.RegularExpressions;

namespace Huddlefield.Store;

/// <summary>
/// Reads the migration scripts embedded in this assembly and checks their numbering.
/// </summary>
internal static partial class EmbeddedMigrations
{
    private const string ResourcePrefix = "Huddlefield.Store.Migrations.";

    [GeneratedRegex(@"^(?<number>\d{4})_(?<name>[a-z0-9]+(?:_[a-z0-9]+)*)\.sql$")]
    private static partial Regex FileNamePattern();

    /// <summary>The embedded scripts, ordered by number.</summary>
    public static IReadOnlyList<Migration> Load()
    {
        var assembly = typeof(EmbeddedMigrations).Assembly;
        var files = new List<(string FileName, string Sql)>();
        foreach (var resource in assembly.GetManifestResourceNames().Where(r => r.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            files.Add((resource[ResourcePrefix.Length..], reader.ReadToEnd()));
        }

        return Parse(files);
    }

    /// <summary>Turns file names and scripts into migrations numbered 1..n.</summary>
    /// <exception cref="InvalidDataException">A file name is malformed, or a number is repeated or missing.</exception>
    public static IReadOnlyList<Migration> Parse(IEnumerable<(string FileName, string Sql)> files)
    {
        var migrations = new List<Migration>();
        foreach (var (fileName, sql) in files)
        {
            var match = FileNamePattern().Match(fileName);
            var number = match.Success ? int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture) : 0;
            if (number == 0)
            {
                throw new InvalidDataException(
                    $"Migration '{fileName}' must be named NNNN_short_name.sql: four digits from 0001, then lower-case words joined by _.");
            }

            migrations.Add(new Migration(number, match.Groups["name"].Value, sql));
        }

        migrations.Sort((a, b) => a.Number.CompareTo(b.Number));
        for (var i = 0; i < migrations.Count; i++)
        {
            var expected = i + 1;
            if (migrations[i].Number != expected)
            {
                var problem = migrations[i].Number < expected ? "is repeated" : "is missing";
                var number = migrations[i].Number < expected ? migrations[i].Number : expected;
                throw new InvalidDataException(
                    $"Migration {number.ToString("D4", CultureInfo.InvariantCulture)} {problem}: migrations are numbered from 0001 with no gaps.");
            }
        }

        return migrations;
    }
}
