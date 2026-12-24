using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Huddlefield.Core;

namespace Huddlefield.Llm.Tests;

/// <summary>
/// One fixture of one lens (<c>lenses/&lt;id&gt;/fixtures/NN-name.*.json</c>), shared by the offline contract test
/// and the opt-in live test.
/// </summary>
/// <param name="Recorded">The recorded model answer; null before a lens's first live recording.</param>
internal sealed record LensFixture(LensDefinition Lens, string Name, Session Session, LensFixture.ExpectedLabels Expected, string? Recorded)
{
    private static readonly string LensesRoot = Path.Combine(AppContext.BaseDirectory, "lenses");

    /// <summary>The shipped model catalog, which maps each lens's model_tier.</summary>
    public static ModelCatalog Models { get; } = ModelCatalog.Load(LensesRoot);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Every (lens id, fixture name) pair under <c>lenses/</c> in the test output.</summary>
    public static TheoryData<string, string> All()
    {
        var data = new TheoryData<string, string>();
        foreach (var transcript in Directory.EnumerateFiles(LensesRoot, "*.transcript.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var lensFolder = Directory.GetParent(Path.GetDirectoryName(transcript)!)!;
            data.Add(lensFolder.Name, Path.GetFileName(transcript).Replace(".transcript.json", "", StringComparison.Ordinal));
        }

        return data;
    }

    public static IEnumerable<string> LensFolders() => Directory.EnumerateDirectories(LensesRoot);

    public static LensFixture Load(string lensId, string name)
    {
        var fixtures = Path.Combine(LensesRoot, lensId, "fixtures");
        var recorded = Path.Combine(fixtures, name + ".recorded.json");
        return new LensFixture(
            LensLoader.Load(Models, Path.Combine(LensesRoot, lensId)),
            name,
            JsonSerializer.Deserialize<Session>(File.ReadAllText(Path.Combine(fixtures, name + ".transcript.json")), Options)!,
            JsonSerializer.Deserialize<ExpectedLabels>(File.ReadAllText(Path.Combine(fixtures, name + ".expected.json")), Options)!,
            File.Exists(recorded) ? File.ReadAllText(recorded) : null);
    }

    /// <summary>
    /// The fixture's recorded.json in the source tree (not the test output), so a live recording lands in the repo.
    /// </summary>
    public string SourceRecordedPath([CallerFilePath] string thisFile = "") =>
        Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", "lenses", Lens.Id, "fixtures", Name + ".recorded.json");

    /// <summary>
    /// Asserts what every lens result must satisfy (rule 3 and the finding contract) and returns the mismatches
    /// against the expected labels.
    /// </summary>
    public IReadOnlyList<string> CheckContract(LensResult result)
    {
        Assert.Equal(LensStatus.Completed, result.Status);
        Assert.Equal(0, result.DroppedFindings);
        Assert.NotEmpty(Expected.Labels);

        var order = Session.Utterances.Select((u, i) => (u.Id, i)).ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);
        var speakers = Session.Utterances.ToDictionary(u => u.Id, u => u.ParticipantId, StringComparer.Ordinal);
        Assert.All(result.Findings, f =>
        {
            // Re-identified, so participants are the speakers' participant ids: the coded utterance's, then for a
            // reply its target's.
            Assert.Equal(
                Lens.Shape == FindingShape.Replies ? [speakers[f.Evidence[0]], speakers[f.Evidence[1]]] : [speakers[f.Evidence[0]]],
                f.Participants);
            Assert.All(f.Evidence.Skip(1), earlier => Assert.True(order[earlier] < order[f.Evidence[0]], $"{earlier} is not before {f.Evidence[0]}"));
        });

        var coded = result.Findings.GroupBy(f => f.Evidence[0], StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList());
        Assert.All(coded, c => Assert.True(c.Value.Count == 1, $"{c.Key} is coded more than once"));
        Assert.All(Expected.Uncoded, id => Assert.False(coded.ContainsKey(id), $"{id} should stay uncoded"));

        string Got(string utterance) => coded.TryGetValue(utterance, out var findings) ? Label(findings[0], Lens.Shape) : "no code";
        return ByDimension(Expected.Scoring)
            ? [.. Expected.Labels.SelectMany(l => DimensionMismatches(l.Code, Got(l.Utterance)).Select(d => $"{l.Utterance} {d}: expected {l.Code}, got {Got(l.Utterance)}"))]
            : [.. Expected.Labels.Where(l => Got(l.Utterance) != l.Expected).Select(l => $"{l.Utterance}: expected {l.Expected}, got {Got(l.Utterance)}")];
    }

    // A reply matches only with the same code and the same target, so "builds_on → u0004" differs from "builds_on → u0006".
    internal static string Label(LensFinding finding, FindingShape shape) =>
        shape == FindingShape.Replies ? $"{finding.Code} → {finding.Evidence[1]}" : finding.Code;

    /// <summary>Share of labels (or, with dimension scoring, of label dimensions) the result matched.</summary>
    public double Agreement(IReadOnlyList<string> mismatches) => Agreement(Expected.Labels.Count, mismatches.Count, Expected.Scoring);

    internal static double Agreement(int labels, int mismatches, string? scoring)
    {
        var total = labels * (ByDimension(scoring) ? Dimensions.Length : 1);
        return (double)(total - mismatches) / total;
    }

    // A typo in expected.json must not quietly fall back to exact codes.
    private static bool ByDimension(string? scoring) => scoring switch
    {
        null => false,
        DimensionScoring => true,
        _ => throw new InvalidDataException($"Unknown scoring '{scoring}' in expected.json: use \"{DimensionScoring}\" or leave it out."),
    };

    // Dimension scoring (interaction-field): a code is up to one pole per dimension (U/D, P/N, F/B), AVE for none, so
    // UF against UPF differs only on P/N. A missing code misses every dimension.
    private const string DimensionScoring = "dimensions";

    private static readonly string[] Dimensions = ["UD", "PN", "FB"];

    internal static IEnumerable<string> DimensionMismatches(string expected, string got) =>
        got == "no code"
            ? Dimensions
            : Dimensions.Where(d => Pole(expected, d) != Pole(got, d));

    private static char Pole(string code, string dimension) => code.FirstOrDefault(dimension.Contains);

    /// <param name="Patterns">The patterns the lens's detectors must find in the recorded answer; null to skip the
    /// check. Checked offline only: a live answer may code differently within min_agreement.</param>
    /// <param name="Scoring">"dimensions" to score each of a code's three dimensions apart; null for exact codes.</param>
    internal sealed record ExpectedLabels(
        [property: JsonPropertyName("min_agreement")] double MinAgreement,
        IReadOnlyList<ExpectedLabel> Labels,
        IReadOnlyList<string> Uncoded,
        IReadOnlyList<ExpectedPattern>? Patterns = null,
        string? Scoring = null);

    /// <param name="Target">For a replies lens, the utterance the reply responds to; it must match too.</param>
    internal sealed record ExpectedLabel(string Utterance, string Code, string? Target = null)
    {
        public string Expected => Target is null ? Code : $"{Code} → {Target}";
    }

    internal sealed record ExpectedPattern(string Detector, IReadOnlyList<string> Utterances);
}
