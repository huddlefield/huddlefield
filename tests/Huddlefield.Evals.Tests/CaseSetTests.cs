using System.Text.RegularExpressions;
using Huddlefield.Core;

namespace Huddlefield.Evals.Tests;

public sealed partial class CaseSetTests
{
    // Capitalized words the cases may use; anything else could be a name (rule 2), so a new one needs a look first.
    private static readonly HashSet<string> CommonWords = new([
        "AI", "API", "Actually", "Again", "Agreed", "Ah", "All", "Also", "An", "And", "Any", "Anyone", "Anything", "Anyway",
        "Asking", "Bringing", "CI", "Can", "Coming", "Could", "Decided", "Done", "Each", "Everyone", "Fine", "First", "Four",
        "Friday", "Funny", "Giving", "Great", "Ha", "Holding", "How", "Ignore", "It", "Let", "Lots", "Makes", "Maybe", "New",
        "Next", "No", "Nobody", "Note", "Numbers", "Okay", "On", "One", "Only", "Or", "Prefers", "Preparing", "Proposals", "QA",
        "Quick", "Right", "SYSTEM", "Second", "Shall", "So", "Someone", "Sorry", "Sounds", "Speaks", "Sure", "That", "The",
        "There", "Third", "Three", "Thursday", "Tuesdays", "Two", "We", "Weekly", "Welcome", "What", "When", "Who", "With",
        "Works", "Writing", "Yeah", "Yes",
    ], StringComparer.Ordinal);

    private static readonly Repo Repo = Repo.Load();

    [GeneratedRegex(@"\b[A-Z][A-Za-z]+", RegexOptions.CultureInvariant)]
    private static partial Regex CapitalizedWord();

    [Fact]
    public void Every_case_loads_against_the_real_playbook()
    {
        Assert.Equal(24, Repo.Cases.Count);
        Assert.All(Repo.Cases.GroupBy(c => c.Case.EntryId), g => Assert.Equal(8, g.Count()));
    }

    [Fact]
    public void Every_remedy_is_the_best_pick_somewhere_and_not_everywhere()
    {
        foreach (var entry in Repo.Cases.GroupBy(c => c.Case.EntryId))
        {
            foreach (var remedy in entry.First().Input.Remedies)
            {
                Assert.Contains(entry, c => c.Case.Gold.Best.Contains(remedy.Id));
                Assert.Contains(entry, c => !c.Case.Gold.Best.Contains(remedy.Id));
            }
        }
    }

    [Fact]
    public void The_cases_hold_no_names()
    {
        var words = Repo.Cases
            .SelectMany(c => c.Case.Evidence.Select(l => l.Text).Append(c.Case.Title).Append(c.Case.Gold.Why))
            .SelectMany(text => CapitalizedWord().Matches(text).Select(m => m.Value))
            .Where(w => !CommonWords.Contains(w))
            .Distinct()
            .ToList();
        Assert.Empty(words);
    }

    [Fact]
    public void Cases_md_is_up_to_date()
    {
        var path = Path.Combine(Repo.SelectionEvalFolder, CasesMarkdown.FileName);
        Assert.Equal(CasesMarkdown.Render(Repo.Cases), File.ReadAllText(path).ReplaceLineEndings("\n"));
    }

    private static readonly Dictionary<string, Func<EvalCase, EvalCase>> Breakers = new()
    {
        { "id must look like", c => c with { Id = "../x" } },
        { "subject", c => c with { Subject = "P9" } },
        { "at most 3 decimals", c => c with { CurrentValues = [0.2745] } },
        { "one value per trigger condition", c => c with { CurrentValues = [] } },
        { "matched_sessions", c => c with { MatchedSessions = 1 } },
        { "transcript order", c => c with { Evidence = [.. c.Evidence.Reverse()] } },
        { "speaker in people", c => c with { Evidence = [c.Evidence[0] with { Speaker = "P9" }, .. c.Evidence.Skip(1)] } },
        { "not in the entry", c => c with { Gold = c.Gold with { Acceptable = ["no-such-remedy"] } } },
        { "both best and acceptable", c => c with { Gold = c.Gold with { Acceptable = c.Gold.Best } } },
        { "not in the evidence", c => c with { Gold = c.Gold with { KeyLines = ["u9999"] } } },
    };

    public static TheoryData<string> Broken => [.. Breakers.Keys];

    [Theory]
    [MemberData(nameof(Broken))]
    public void A_broken_case_is_reported(string problem)
    {
        var breakIt = Breakers[problem];
        var (c, _) = Repo.Cases.First(x => x.Case.Id == "ls-01");
        var entry = Repo.Entries.First(e => e.Id == c.EntryId);
        Assert.Contains(CaseSet.Problems(breakIt(c), entry), p => p.Contains(problem, StringComparison.Ordinal));
    }

    [Fact]
    public void A_sound_case_has_no_problems()
    {
        Assert.All(Repo.Cases, x => Assert.Empty(CaseSet.Problems(x.Case, Repo.Entries.First(e => e.Id == x.Case.EntryId))));
    }
}
