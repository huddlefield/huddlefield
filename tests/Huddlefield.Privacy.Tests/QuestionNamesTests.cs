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

    [Fact]
    public void WithCodes_LabelThatLooksLikeACode_NeverRedirectsATypedCode()
    {
        var names = new QuestionNames([Person("P1", "Dana", "P2", "p2"), Person("P2", "Sam", "Sam")]);

        Assert.Equal("How was P2?", names.WithCodes("How was P2?"));
    }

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
