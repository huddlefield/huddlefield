using Huddlefield.Core;

namespace Huddlefield.Llm.Tests;

public sealed class PlaybookLoaderTests : IDisposable
{
    private const string PersonEntry = """
        {
          // Comments and trailing commas are allowed, as in lens.json.
          "$schema": "entry.schema.json",
          "id": "sample-entry",
          "version": 1,
          "name": "Sample",
          "description": "Takes little of the talk time and mostly follows.",
          "source": { "framework": "Sample framework", "citation": "Author (2020)" },
          "trigger": {
            "sessions": 2,
            "person": {
              "metrics": [{ "metric": "speaking_share_vs_even", "op": "at_most", "value": 0.5 }],
              "lens_codes": [{ "lens": "action-modes", "code": "follow", "op": "at_least", "share": 0.5, "min_acts": 4 }]
            }
          },
          "remedies": [
            { "id": "go-around", "audience": "facilitator", "action": "Open with a go-around." },
            { "id": "prepared-point", "audience": "person", "action": "Bring one prepared point." },
          ],
          "success_check": { "metric": "speaking_share_vs_even", "direction": "increase", "target": 0.75 }
        }
        """;

    private const string GroupEntry = """
        {
          "id": "sample-entry",
          "version": 3,
          "name": "Sample",
          "description": "Proposals follow each other and nobody takes them up.",
          "source": { "framework": "Sample framework", "citation": "Author (2020)" },
          "trigger": { "sessions": 1, "group": { "patterns": [{ "detector": "action-modes.unanswered_proposals", "min_count": 2 }] } },
          "remedies": [
            { "id": "take-up", "audience": "facilitator", "action": "Ask for a follow or an oppose." },
            { "id": "open-list", "audience": "team", "action": "Keep a list of open proposals." }
          ],
          "success_check": { "pattern": "action-modes.unanswered_proposals", "direction": "decrease", "target": 0 }
        }
        """;

    private static readonly ModelCatalog Models = ModelCatalog.Load(Path.Combine(AppContext.BaseDirectory, "lenses"));

    private static readonly LensDefinition[] Lenses =
    [
        .. Directory.EnumerateDirectories(Path.Combine(AppContext.BaseDirectory, "lenses")).Select(f => LensLoader.Load(Models, f)),
    ];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "huddlefield-playbook-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // Writes a playbook folder holding the given entries, each as <name>.json.
    private string WritePlaybook(params (string Name, string Text)[] entries)
    {
        Directory.CreateDirectory(_root);
        foreach (var (name, text) in entries)
        {
            File.WriteAllText(Path.Combine(_root, name + ".json"), text);
        }

        return _root;
    }

    private static string With(string entry, string oldText, string newText)
    {
        Assert.Contains(oldText, entry, StringComparison.Ordinal);
        return entry.Replace(oldText, newText, StringComparison.Ordinal);
    }

    private static string PersonWith(string oldText, string newText) => With(PersonEntry, oldText, newText);

    private static string GroupWith(string oldText, string newText) => With(GroupEntry, oldText, newText);

    [Fact]
    public void PersonEntry_IsRead()
    {
        var entry = Assert.Single(PlaybookLoader.Load(WritePlaybook(("sample-entry", PersonEntry)), Lenses));

        Assert.Equal("sample-entry", entry.Id);
        Assert.Equal(1, entry.Version);
        Assert.Equal("Sample", entry.Name);
        Assert.Equal("Sample framework", entry.Framework);
        Assert.Equal("Author (2020)", entry.Citation);
        Assert.Equal(2, entry.Trigger.Sessions);
        Assert.Null(entry.Trigger.Group);
        Assert.Equal([new MetricCondition(TriggerMetric.SpeakingShareVsEven, ConditionOp.AtMost, 0.5)], entry.Trigger.Person!.Metrics);
        Assert.Equal([new LensCodeCondition("action-modes", "follow", ConditionOp.AtLeast, 0.5, 4)], entry.Trigger.Person.LensCodes);
        Assert.Equal(
            [new Remedy("go-around", RemedyAudience.Facilitator, "Open with a go-around."), new Remedy("prepared-point", RemedyAudience.Person, "Bring one prepared point.")],
            entry.Remedies);
        Assert.Equal(new SuccessCheck(TriggerMetric.SpeakingShareVsEven, null, null, null, CheckDirection.Increase, 0.75), entry.SuccessCheck);
    }

    [Fact]
    public void PersonEntry_CheckedByALensCode_IsRead()
    {
        var text = PersonWith(
            "\"success_check\": { \"metric\": \"speaking_share_vs_even\", \"direction\": \"increase\", \"target\": 0.75 }",
            "\"success_check\": { \"lens\": \"action-modes\", \"code\": \"follow\", \"direction\": \"decrease\", \"target\": 0.3 }");

        var entry = Assert.Single(PlaybookLoader.Load(WritePlaybook(("sample-entry", text)), Lenses));

        Assert.Equal(new SuccessCheck(null, "action-modes", "follow", null, CheckDirection.Decrease, 0.3), entry.SuccessCheck);
    }

    [Fact]
    public void GroupEntry_IsRead()
    {
        var entry = Assert.Single(PlaybookLoader.Load(WritePlaybook(("sample-entry", GroupEntry)), Lenses));

        Assert.Null(entry.Trigger.Person);
        Assert.Equal([new PatternCondition("action-modes.unanswered_proposals", 2)], entry.Trigger.Group!.Patterns);
        Assert.Equal(new SuccessCheck(null, null, null, "action-modes.unanswered_proposals", CheckDirection.Decrease, 0), entry.SuccessCheck);
    }

    [Fact]
    public void PersonEntry_WithOnlyLensCodes_IsRead()
    {
        var text = With(
            PersonWith("\"metrics\": [{ \"metric\": \"speaking_share_vs_even\", \"op\": \"at_most\", \"value\": 0.5 }],", ""),
            "\"success_check\": { \"metric\": \"speaking_share_vs_even\", \"direction\": \"increase\", \"target\": 0.75 }",
            "\"success_check\": { \"lens\": \"action-modes\", \"code\": \"follow\", \"direction\": \"decrease\", \"target\": 0.3 }");

        var entry = Assert.Single(PlaybookLoader.Load(WritePlaybook(("sample-entry", text)), Lenses));

        Assert.Empty(entry.Trigger.Person!.Metrics);
    }

    [Fact]
    public void Entries_AreReadInIdOrder_AndTheSchemaAndSubfoldersAreSkipped()
    {
        var root = WritePlaybook(
            ("zeta", With(PersonEntry, "\"sample-entry\"", "\"zeta\"")),
            ("alpha", With(GroupEntry, "\"sample-entry\"", "\"alpha\"")),
            ("entry.schema", "{ \"not\": \"an entry\" }"));
        Directory.CreateDirectory(Path.Combine(root, "selection"));
        File.WriteAllText(Path.Combine(root, "selection", "selection.json"), "{}");

        var entries = PlaybookLoader.Load(root, Lenses);

        Assert.Equal(["alpha", "zeta"], entries.Select(e => e.Id));
    }

    public static TheoryData<string, string> BrokenEntries => new()
    {
        { "{ \"id\": ", "sample-entry.json is not valid JSON" },
        { PersonWith("\"version\": 1,", "\"version\": 1, \"owner\": \"me\","), "$: property 'owner' is not allowed" },
        { PersonWith("\"version\": 1", "\"version\": 1.0"), "version must be a whole number" },
        { PersonWith("\"sessions\": 2", "\"sessions\": 2.0"), "trigger.sessions must be a whole number" },
        { PersonWith("\"min_acts\": 4", "\"min_acts\": 4.0"), "min_acts must be a whole number" },
        { GroupWith("\"min_count\": 2", "\"min_count\": 2.0"), "min_count must be a whole number" },
        { PersonWith("\"sessions\": 2", "\"sessions\": 0"), "$.trigger.sessions: expected a value of at least 1, found 0" },
        { PersonWith("\"id\": \"sample-entry\"", "\"id\": \"Sample_Entry\""), "id 'Sample_Entry' must be lowercase letters and digits joined by single hyphens" },
        { PersonWith("\"metric\": \"speaking_share_vs_even\", \"op\"", "\"metric\": \"talk_share\", \"op\""), "$.trigger.person.metrics[0].metric: 'talk_share' is not one of" },
        { PersonWith("\"share\": 0.5", "\"share\": 1.5"), "$.trigger.person.lens_codes[0].share: expected a value of at most 1, found 1.5" },
        { PersonWith("\"lens\": \"action-modes\"", "\"lens\": \"bales\""), "trigger: unknown lens 'bales'" },
        { PersonWith("\"code\": \"follow\"", "\"code\": \"lead\""), "trigger: lens 'action-modes' has no code 'lead'" },
        { GroupWith("\"detector\": \"action-modes.unanswered_proposals\"", "\"detector\": \"action-modes.covert_opposition\""), "trigger: unknown pattern 'action-modes.covert_opposition'" },
        { PersonWith("\"sessions\": 2,", "\"sessions\": 2, \"group\": { \"patterns\": [{ \"detector\": \"action-modes.unanswered_proposals\", \"min_count\": 1 }] },"), "trigger needs exactly one of person and group" },
        { GroupWith("\"group\": { \"patterns\": [{ \"detector\": \"action-modes.unanswered_proposals\", \"min_count\": 2 }] }", "\"other\": 1"), "$.trigger: property 'other' is not allowed" },
        { GroupWith(", \"group\": { \"patterns\": [{ \"detector\": \"action-modes.unanswered_proposals\", \"min_count\": 2 }] }", ""), "trigger needs exactly one of person and group" },
        {
            With(PersonWith("\"metrics\": [{ \"metric\": \"speaking_share_vs_even\", \"op\": \"at_most\", \"value\": 0.5 }],", ""),
                "\"lens_codes\": [{ \"lens\": \"action-modes\", \"code\": \"follow\", \"op\": \"at_least\", \"share\": 0.5, \"min_acts\": 4 }]", ""),
            "trigger.person needs at least one metric or lens code"
        },
        { GroupWith("\"patterns\": [", "\"metrics\": [], \"patterns\": ["), "$.trigger.group: property 'metrics' is not allowed" },
        { GroupWith("\"patterns\": [{ \"detector\": \"action-modes.unanswered_proposals\", \"min_count\": 2 }]", "\"patterns\": []"), "$.trigger.group.patterns: expected at least 1 item(s), found 0" },
        { PersonWith("\"id\": \"prepared-point\"", "\"id\": \"go-around\""), "remedy id 'go-around' is used more than once" },
        { PersonWith("\"id\": \"prepared-point\"", "\"id\": \"Prepared point\""), "remedy id 'Prepared point' must be lowercase letters and digits joined by single hyphens" },
        { GroupWith("\"audience\": \"team\"", "\"audience\": \"person\""), "remedy 'open-list': audience person needs a person trigger" },
        { PersonWith("\"audience\": \"facilitator\"", "\"audience\": \"coach\""), "$.remedies[0].audience: 'coach' is not one of facilitator, team, person" },
        { PersonWith("\"success_check\": { \"metric\": \"speaking_share_vs_even\",", "\"success_check\": { \"metric\": \"speaking_share_vs_even\", \"pattern\": \"action-modes.unanswered_proposals\","), "success_check needs exactly one of metric, lens with code, or pattern" },
        { PersonWith("\"success_check\": { \"metric\": \"speaking_share_vs_even\",", "\"success_check\": { \"lens\": \"action-modes\","), "success_check needs exactly one of metric, lens with code, or pattern" },
        { PersonWith("\"success_check\": { \"metric\": \"speaking_share_vs_even\",", "\"success_check\": {"), "success_check needs exactly one of metric, lens with code, or pattern" },
        { PersonWith("\"success_check\": { \"metric\": \"speaking_share_vs_even\",", "\"success_check\": { \"lens\": \"action-modes\", \"code\": \"lead\","), "success_check: lens code 'action-modes/lead' is not a condition of the trigger" },
        { PersonWith("\"success_check\": { \"metric\": \"speaking_share_vs_even\",", "\"success_check\": { \"metric\": \"turns\","), "success_check: metric 'turns' is not a condition of the trigger" },
        { PersonWith("\"direction\": \"increase\"", "\"direction\": \"decrease\""), "success_check.direction must be 'increase' for a trigger condition that is at_most" },
        { PersonWith("\"target\": 0.75", "\"target\": 0.5"), "success_check.target 0.5 must be above the trigger's threshold 0.5" },
        { GroupWith("\"target\": 0", "\"target\": 2"), "success_check.target 2 must be below the trigger's threshold 2" },
        {
            PersonWith("\"success_check\": { \"metric\": \"speaking_share_vs_even\", \"direction\": \"increase\", \"target\": 0.75 }",
                "\"success_check\": { \"lens\": \"action-modes\", \"code\": \"follow\", \"direction\": \"decrease\", \"target\": 1.5 }"),
            "success_check.target: a lens code share is at most 1"
        },
        {
            PersonWith("\"metrics\": [{ \"metric\": \"speaking_share_vs_even\", \"op\": \"at_most\", \"value\": 0.5 }]",
                "\"metrics\": [{ \"metric\": \"speaking_share_vs_even\", \"op\": \"at_most\", \"value\": 0.5 }, { \"metric\": \"speaking_share_vs_even\", \"op\": \"at_least\", \"value\": 0.2 }]"),
            "trigger: metric 'speaking_share_vs_even' is used more than once"
        },
        {
            PersonWith("\"min_acts\": 4 }]", "\"min_acts\": 4 }, { \"lens\": \"action-modes\", \"code\": \"follow\", \"op\": \"at_most\", \"share\": 0.4, \"min_acts\": 4 }]"),
            "trigger: lens code 'action-modes/follow' is used more than once"
        },
        {
            GroupWith("\"min_count\": 2 }]", "\"min_count\": 2 }, { \"detector\": \"action-modes.unanswered_proposals\", \"min_count\": 1 }]"),
            "trigger: pattern 'action-modes.unanswered_proposals' is used more than once"
        },
        { PersonWith("\"framework\": \"Sample framework\"", "\"framework\": \"Personality types\""), "source.framework: 'Personality' describes a person, not behaviour (rule 4)" },
        { PersonWith("\"success_check\": { \"metric\": \"speaking_share_vs_even\",", "\"success_check\": { \"pattern\": \"action-modes.unanswered_proposals\","), "success_check: a person trigger is checked by a metric or a lens code" },
        { GroupWith("\"success_check\": { \"pattern\": \"action-modes.unanswered_proposals\",", "\"success_check\": { \"metric\": \"turns\","), "success_check: a group trigger is checked by a pattern" },
        { GroupWith("\"success_check\": { \"pattern\": \"action-modes.unanswered_proposals\",", "\"success_check\": { \"pattern\": \"action-modes.covert_opposition\","), "success_check: pattern 'action-modes.covert_opposition' is not a condition of the trigger" },
        { PersonWith("\"Bring one prepared point.\"", "\"Help the introverted person speak.\""), "remedies[1].action: 'introverted' describes a person, not behaviour (rule 4)" },
        { PersonWith("\"description\": \"Takes", "\"description\": \"A toxic pattern: takes"), "description: 'toxic' describes a person, not behaviour (rule 4)" },
        { PersonWith("\"name\": \"Sample\"", "\"name\": \"Lazy listener\""), "name: 'Lazy' describes a person, not behaviour (rule 4)" },
    };

    [Fact]
    public void IdThatDoesNotMatchTheFileName_Fails()
    {
        var path = WritePlaybook(("other", PersonEntry));

        var ex = Assert.Throws<InvalidDataException>(() => PlaybookLoader.Load(path, Lenses));

        Assert.Contains("id 'sample-entry' does not match the file name 'other'", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Pattern_NoLoadedLensFinds_Fails()
    {
        // A detector runs only on a lens that opts into it, so without action-modes this trigger could never fire.
        var path = WritePlaybook(("sample-entry", GroupEntry));

        var ex = Assert.Throws<InvalidDataException>(() => PlaybookLoader.Load(path, [.. Lenses.Where(l => l.Id != "action-modes")]));

        Assert.Contains("trigger: no loaded lens finds pattern 'action-modes.unanswered_proposals'", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingFolder_Fails()
    {
        var ex = Assert.Throws<InvalidDataException>(() => PlaybookLoader.Load(Path.Combine(_root, "nope"), Lenses));

        Assert.Contains("folder not found", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FolderWithoutEntries_Fails()
    {
        var path = WritePlaybook(("entry.schema", "{}"));

        var ex = Assert.Throws<InvalidDataException>(() => PlaybookLoader.Load(path, Lenses));

        Assert.Contains("no entries", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RealPlaybook_Loads()
    {
        var entries = PlaybookLoader.Load(Path.Combine(AppContext.BaseDirectory, "playbook"), Lenses);

        Assert.Equal(["low-speaking-share", "unanswered-proposals", "untested-agreement"], entries.Select(e => e.Id));
    }

    [Fact]
    public void RepositoryEntrySchema_IsTheOneTheLoaderUses()
    {
        // playbook/entry.schema.json is embedded in Huddlefield.Llm; editors read the file, the loader the copy.
        var repoFile = Path.Combine(AppContext.BaseDirectory, "playbook", "entry.schema.json");

        Assert.Equal(File.ReadAllText(repoFile), PlaybookLoader.EntrySchemaText);
    }

    [Theory]
    [MemberData(nameof(BrokenEntries))]
    public void BrokenEntry_FailsWithTheFileAndReason(string text, string expected)
    {
        var path = WritePlaybook(("sample-entry", text));

        var ex = Assert.Throws<InvalidDataException>(() => PlaybookLoader.Load(path, Lenses));

        Assert.Contains(Path.Combine(path, "sample-entry.json"), ex.Message, StringComparison.Ordinal);
        Assert.Contains(expected, ex.Message, StringComparison.Ordinal);
    }
}
