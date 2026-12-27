using Huddlefield.Core;

namespace Huddlefield.Privacy.Tests;

// The cases of assistant/tests/test_names.py, which holds the same rules (ADR 0019): change both.
public class QuestionNamesTests
{
    private static readonly QuestionNames Team =
        People("Dana Lee", "Sam Ortiz", "Zoë Müller-Łuk", "Will Young", "Mark O'Brien", "Speaker 6");

    private static readonly QuestionNames Labelled = new(
    [
        Person("P1", "Dana Lee", "Dana Lee", "DL (Acme)"),
        Person("P2", "Sam Ortiz", "Sam Ortiz"),
        Person("P12", "Priya | Acme", "Priya"),
    ]);

    private static Person Person(string pseudonym, string name, params string[] labels) =>
        new(Guid.NewGuid(), pseudonym, name, labels);

    private static QuestionNames People(params string[] names) =>
        new([.. names.Select((name, i) => Person($"P{i + 1}", name, name))]);

    [Theory]
    [InlineData("**P1** spoke most, P1's share grew.", "**Dana Lee** spoke most, Dana Lee's share grew.")]
    [InlineData("P1-P2 and _P12_", "Dana Lee-Sam Ortiz and _Priya | Acme_")]
    [InlineData("| P12 | 38% |", @"| Priya \| Acme | 38% |")]
    [InlineData("P1\n| P12 |\nP12", "Dana Lee\n| Priya \\| Acme |\nPriya | Acme")]
    [InlineData("anon-1, P9, XP1, P1x, P01 and p1 stay", "anon-1, P9, XP1, P1x, P01 and p1 stay")]
    public void WithNames_ReplacesOnlyKnownWholePseudonyms(string answer, string expected) =>
        Assert.Equal(expected, Labelled.WithNames(answer));

    [Fact]
    public void WithNames_PeopleWhoShareAName_KeepTheirCode()
    {
        var names = new QuestionNames([Person("P1", "Alex", "a"), Person("P2", "alex", "b"), Person("P3", "Kai", "c")]);

        Assert.Equal("Alex (P1), alex (P2), Kai", names.WithNames("P1, P2, P3"));
    }

    [Theory]
    [InlineData("How did Dana's share change?", "How did P1's share change?")]
    [InlineData("Dana Lee, dana  LEE, DANA and Lee", "P1, P1, P1 and P1")]
    [InlineData("Did Dana\nLee interrupt Ortiz?", "Did P1 interrupt P2?")]
    [InlineData("zoe muller-luk, Zoë and Zoe\u0308", "P3, P3 and P3")]
    [InlineData("Mark O\u2019Brien\u2019s and o'brien's turns", "P5\u2019s and P5's turns")]
    [InlineData("How long will it take young teams to mark progress?", "How long will it take young teams to mark progress?")]
    [InlineData("Did Will and Mark agree?", "Did P4 and P5 agree?")]
    [InlineData("Compare P1 with speaker 6", "Compare P1 with P6")]
    [InlineData("Danas, Samantha and Danna stay", "Danas, Samantha and Danna stay")]
    [InlineData("Zoë İpek ß Łuk ﬁ Dana.", "P3 İpek ß P3 ﬁ P1.")]
    public void WithCodes_TurnsNamesIntoPseudonyms(string typed, string sent) =>
        Assert.Equal(sent, Team.WithCodes(typed));

    [Theory]
    [InlineData("Dana Lee (Acme)", "How was Dana Lee? And Lee at Acme?", "How was P1? And P1 at Acme?")]
    [InlineData("Dana Lee | Acme", "Dana Lee at Acme", "P1 at Acme")]
    [InlineData("Lee, Dana (Contoso)", "Dana, Dana Lee and Lee, Dana", "P1, P1 and P1")]
    [InlineData("Dr. Dana Lee Jr.", "Dana, Lee, Dana Lee and Dr. Dana Lee Jr.", "P1, P1, P1 and P1")]
    [InlineData("Dana Marie van der Berg", "Dana Berg, Marie and Dana van der Berg", "P1, P1 and P1 van der P1")]
    [InlineData("William (Bill) Young", "Did Bill or William Young talk?", "Did P1 or P1 talk?")]
    [InlineData("Ana Ruiz-Soto", "Ruiz, Ruiz-Soto and Ana Soto", "P1, P1 and P1")]
    [InlineData("dana.lee@example.com", "Dana Lee or dana.lee@example.com", "P1 or P1")]
    [InlineData("Speaker 6", "Which speaker talked 6 times, Speaker 6?", "Which speaker talked 6 times, P1?")]
    [InlineData("Minh Le", "Did Le talk?", "Did P1 talk?")]
    [InlineData("김 민수", "민수가 김민수", "P1가 P1")]
    [InlineData("민수", "문서 요약", "문서 요약")]
    [InlineData("Dana Lee", "Dana가 말했나", "P1가 말했나")]
    [InlineData("かな", "がな かなさん", "がな P1さん")]
    [InlineData("محمد", "هل تحدث محمد\u064F كثيرا", "هل تحدث P1\u064F كثيرا")]
    [InlineData("राम", "राम\u0902 बोला", "P1\u0902 बोला")]
    [InlineData("Dana Lee", "Dana\uFE0F or Dana\u203F talked", "P1 or P1\u203F talked")]
    [InlineData("\U00010414\U0001042F", "Did \U0001043C\U0001042F talk?", "Did P1 talk?")]
    [InlineData("Dana Lee@acme (Sales) [x]", "Did Lee talk?", "Did P1 talk?")]
    [InlineData("Dana Lee", "How did _Dana_ or dana_lee do?", "How did _P1_ or P1_P1 do?")]
    [InlineData("Adébáyọ\u0300", "How did Adebayo do?", "How did P1 do?")]
    [InlineData("Adebayo", "How did Adébáyọ\u0300 do?", "How did P1 do?")]
    [InlineData("Guest (Dana Lee)", "Did Dana Lee or a guest talk?", "Did P1 or a guest talk?")]
    [InlineData("Room 4 | Dana Lee", "Did Dana talk?", "Did P1 talk?")]
    [InlineData("Dana's iPhone", "Did Dana interrupt on the iPhone?", "Did P1 interrupt on the iPhone?")]
    [InlineData("Dana\u2019s iPhone", "Did Dana\u2019s share grow?", "Did P1\u2019s share grow?")]
    [InlineData("Mette Kjær", "Did Kjaer, Kjær or KJÆR lead?", "Did P1, P1 or P1 lead?")]
    [InlineData("Jan Strauß", "Did Strauss, STRAUSS or Strauß lead?", "Did P1, P1 or P1 lead?")]
    [InlineData("Jörg Müller", "Did Joerg Mueller or Jorg Muller lead?", "Did P1 or P1 lead?")]
    [InlineData("Νίκος", "Did ΝΙΚΟΣ interrupt?", "Did P1 interrupt?")]
    [InlineData("A", "Did A plan or a break help?", "Did A plan or a break help?")]
    [InlineData("Guest", "Did a guest interrupt?", "Did a guest interrupt?")]
    [InlineData("Minh Do", "How do they do in meetings, and did Do talk?", "How do they do in meetings, and did P1 talk?")]
    [InlineData("Lee In-ho", "Who spoke in May, In-ho?", "Who spoke in May, P1?")]
    [InlineData("Will Young", "Did will Young talk more?", "Did P1 talk more?")]
    [InlineData("Will Young", "Will interrupted whom? Did Will?", "P1 interrupted whom? Did P1?")]
    [InlineData("Will Young", "Will the team agree? Will P2 talk?", "Will the team agree? Will P2 talk?")]
    public void WithCodes_RecognizesThePartsOfARealMeetingName(string name, string typed, string sent) =>
        Assert.Equal(sent, People(name).WithCodes(typed));

    [Fact]
    public void WithCodes_RecognizesALabel() =>
        Assert.Equal("Did P1 or P12 lead?", Labelled.WithCodes("Did DL (Acme) or Priya lead?"));

    [Fact]
    public void WithCodes_SharedSurname_IsSettledByTheFirstNameBesideIt() =>
        Assert.Equal("P1 and P2", People("Dana Marie Lee", "Lee Park").WithCodes("Dana Lee and Lee Park"));

    [Fact]
    public void WithCodes_SharedFirstName_IsSettledByTheFullName() =>
        Assert.Equal("P1 and P2", People("Dana Lee", "Dana Park").WithCodes("Dana Lee and Dana Park"));

    [Theory]
    [InlineData("How was Dana?")]
    [InlineData("Did Lee talk?")]
    public void WithCodes_NameThatFitsTwoPeople_IsRefusedWithTheChoices(string typed)
    {
        var error = Assert.Throws<AmbiguousNameException>(() => People("Dana Lee", "Dana Lee", "Lee Park").WithCodes(typed));

        Assert.Contains("Dana Lee (P1), Dana Lee (P2)", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("P2")]
    [InlineData("p2")]
    [InlineData("P2.")]
    [InlineData("(P2)")]
    [InlineData("#P2")]
    [InlineData("P2's")]
    [InlineData("P2, P3")]
    public void WithCodes_LabelThatLooksLikeACode_NeverRedirectsATypedCode(string label)
    {
        var names = new QuestionNames([Person("P1", "Dana", label), Person("P2", "Sam", "Sam")]);
        var typed = $"How was P2? About P2. And {label} too";

        Assert.Equal(typed, names.WithCodes(typed));
    }

    [Fact]
    public void WithCodes_LabelWithACodeAndMore_IsStillRecognized() =>
        Assert.Equal("Did P1 talk?", People("p2@example.com").WithCodes("Did p2@example.com talk?"));

    [Fact]
    public void CraftedLabel_DoesNotStallTheMatch()
    {
        var names = People(string.Concat(Enumerable.Repeat("@a(b)", 400)) + " x", "Dana Lee");

        Assert.Equal("Did P2 talk?", names.WithCodes("Did Dana talk?"));
    }

    [Fact]
    public void WithCodes_HalfASurrogatePair_IsReplacedNotRefused() =>
        Assert.Equal("\uFFFD P1", Team.WithCodes("\uD83D Dana"));

    [Fact]
    public void LeftAsWords_ReportsUncapitalizedWordsThatAreAlsoNames()
    {
        var names = People("Will Young", "Mark Ng");
        const string typed = "how long will it take, and how did mark do? will young people talk?";

        Assert.Equal(typed, names.WithCodes(typed));
        Assert.Equal(["will", "mark", "will young"], names.LeftAsWords(typed));
        Assert.Equal(["will young"], names.LeftAsWords("Did Mark and will young talk?"));
    }

    [Fact]
    public void WordThatStartsASentence_IsNotTakenForThePerson_ButReported()
    {
        var names = People("Will Young", "Will Park", "Dana Lee", "Minh Do");
        const string typed = "Will Dana speak more? Do they do it?";

        Assert.Equal("Will P3 speak more? Do they do it?", names.WithCodes(typed));
        Assert.Equal(["will", "do"], names.LeftAsWords(typed));
        Assert.Throws<AmbiguousNameException>(() => names.WithCodes("Will spoke most, right?"));
    }

    [Fact]
    public void WithCodes_NameWithItsCode_IsThatPerson()
    {
        var names = People("Dana Lee", "Dana Lee");

        Assert.Equal("Did P2 or P1 talk?", names.WithCodes("Did Dana Lee (P2) or Dana (P1) talk?"));
        Assert.Throws<AmbiguousNameException>(() => names.WithCodes("Did Dana Lee (P9) talk?"));
    }

    [Fact]
    public void NobodyInTheWorkspace_ChangesNothing()
    {
        var names = new QuestionNames([]);

        Assert.Equal("Did Dana talk?", names.WithCodes("Did Dana talk?"));
        Assert.Empty(names.LeftAsWords("will it?"));
        Assert.Equal("P1", names.WithNames("P1"));
    }

    [Fact]
    public void ToString_NeverShowsANameOrLabel() => Assert.Equal("QuestionNames (3 people)", Labelled.ToString());

    // Without ICU "Jose" can't be matched to José, so no question is coded at all (rule 2).
    [Fact]
    public void WithoutIcu_QuestionNamesRefuse()
    {
        Assert.SkipWhen(AccentFolding.IsAvailable, "This system has ICU; CI runs this test without it.");

        Assert.Throws<InvalidOperationException>(() => new QuestionNames([Person("P1", "Dana Lee", "Dana Lee")]));
    }
}
