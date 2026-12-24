namespace Huddlefield.Core.Tests;

public class TrendRulesTests
{
    private static PersonSessionHistory Session(
        int day, double? share, int people = 4, int given = 0, int received = 0, params LensCodeCounts[] lenses) =>
        new(Guid.NewGuid(), new DateOnly(2026, 10, day), $"sync-{day:00}.vtt", people, share, 10, given, received, 1, lenses);

    private static LensCodeCounts ActionModes(int moves, int follows, int version = 2, string? model = null) =>
        new("action-modes", version, new Dictionary<string, int> { ["move"] = moves, ["follow"] = follows }.Where(c => c.Value > 0).ToDictionary(), model);

    // The four synthetic sessions from the plan: Sarah talks well above an even share and mostly makes moves.
    private static readonly PersonSessionHistory[] FourSessions =
    [
        Session(1, 0.48, given: 1, lenses: ActionModes(5, 1)),
        Session(8, 0.55, given: 2, lenses: ActionModes(6, 1)),
        Session(15, 0.61, people: 3, given: 3, received: 1, lenses: ActionModes(7, 2)),
        Session(22, 0.52, given: 2, lenses: ActionModes(5, 2)),
    ];

    [Fact]
    public void FourSessions_ShowTheExpectedPatterns()
    {
        var lines = TrendRules.Evaluate(FourSessions);

        Assert.Equal(
            [
                (TrendStrength.Pattern, 4, "Speaks well above an even share: 4 sessions in a row (48–61 % vs an even 25–33 %)."),
                (TrendStrength.Pattern, 3, "Interrupts others: 3 sessions in a row (2–3 times per session)."),
                (TrendStrength.Pattern, 4, "Most coded acts are 'move' (action-modes v2): 4 coded sessions in a row (71–86 % of coded acts)."),
            ],
            lines.Select(l => (l.Strength, l.Sessions, l.Description)));
    }

    [Fact]
    public void TwoSessions_ShowOnlyEmerging()
    {
        var lines = TrendRules.Evaluate(FourSessions[..2]);

        Assert.NotEmpty(lines);
        Assert.All(lines, l => Assert.Equal(TrendStrength.Emerging, l.Strength));
        Assert.Contains("Speaks well above an even share: latest 2 sessions (48–55 % vs an even 25 %).", lines.Select(l => l.Description));
        Assert.Contains("Interrupts others: latest session (2 times per session).", lines.Select(l => l.Description));
    }

    [Fact]
    public void BehaviourThatChangedInTheLatestSession_IsNoLongerShown()
    {
        var changed = FourSessions.Append(Session(29, 0.25, given: 0, lenses: ActionModes(2, 4))).ToArray();

        var lines = TrendRules.Evaluate(changed);

        Assert.DoesNotContain(lines, l => l.Description.StartsWith("Speaks well above", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Description.StartsWith("Interrupts others", StringComparison.Ordinal));
        Assert.Contains("Most coded acts are 'follow' (action-modes v2): latest coded session (67 % of coded acts).", lines.Select(l => l.Description));
    }

    [Fact]
    public void QuietSpeaker_AndOneWhoIsInterrupted_AreDescribed()
    {
        PersonSessionHistory[] history = [Session(1, 0.10, received: 2), Session(8, 0.05, received: 3), Session(15, 0.12, received: 2)];

        var lines = TrendRules.Evaluate(history).Select(l => l.Description).ToList();

        Assert.Contains("Speaks well below an even share: 3 sessions in a row (5–12 % vs an even 25 %).", lines);
        Assert.Contains("Is interrupted: 3 sessions in a row (2–3 times per session).", lines);
    }

    [Fact]
    public void ActMix_UsesOnlyTheLatestLensVersion()
    {
        PersonSessionHistory[] history =
        [
            Session(1, 0.25, lenses: ActionModes(5, 0, version: 1)),
            Session(8, 0.25, lenses: ActionModes(5, 0, version: 1)),
            Session(15, 0.25, lenses: ActionModes(5, 0, version: 2)),
        ];

        var line = Assert.Single(TrendRules.Evaluate(history));

        Assert.Equal((TrendStrength.Emerging, 1), (line.Strength, line.Sessions));
        Assert.Contains("(action-modes v2): latest coded session", line.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void ActMix_UsesOnlyTheModelThatAnsweredTheLatestRun()
    {
        PersonSessionHistory[] history =
        [
            Session(1, 0.25, lenses: ActionModes(5, 0, model: "claude-sonnet-5-5")),
            Session(8, 0.25, lenses: ActionModes(5, 0, model: "claude-opus-5-5")),
            Session(15, 0.25, lenses: ActionModes(5, 0, model: "claude-sonnet-5-5")),
            Session(22, 0.25, lenses: ActionModes(5, 0, model: "claude-sonnet-5-5")),
        ];

        var line = Assert.Single(TrendRules.Evaluate(history));

        // The opus session is not evidence either way: the three sonnet sessions still make a pattern.
        Assert.Equal((TrendStrength.Pattern, 3), (line.Strength, line.Sessions));
        Assert.Contains("(action-modes v2, claude-sonnet-5-5): 3 coded sessions in a row", line.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void SessionsTheLensDidNotRunOn_DoNotBreakTheActStreak()
    {
        PersonSessionHistory[] history =
        [
            Session(1, 0.25, lenses: ActionModes(5, 0)),
            Session(8, 0.25, lenses: ActionModes(4, 1)),
            Session(15, 0.25),
            Session(22, 0.25, lenses: ActionModes(6, 1)),
        ];

        var line = Assert.Single(TrendRules.Evaluate(history));

        Assert.Equal((TrendStrength.Pattern, 3), (line.Strength, line.Sessions));
    }

    [Fact]
    public void FewerThanFourCodedActs_DoNotCount()
    {
        PersonSessionHistory[] history = [Session(1, 0.25, lenses: ActionModes(3, 0))];

        Assert.Empty(TrendRules.Evaluate(history));
    }

    [Fact]
    public void SessionWithoutTiming_BreaksTheTalkShareStreak()
    {
        PersonSessionHistory[] history = [Session(1, 0.6), Session(8, 0.6), Session(15, null)];

        Assert.Empty(TrendRules.Evaluate(history));
    }

    [Fact]
    public void NoHistory_HasNoLines() => Assert.Empty(TrendRules.Evaluate([]));

    [Fact]
    public void EveryLine_DescribesBehaviourNotThePerson()
    {
        PersonSessionHistory[] everything =
        [
            .. FourSessions,
            Session(29, 0.05, given: 4, received: 4, lenses: ActionModes(1, 6)),
        ];

        var lines = TrendRules.Evaluate(FourSessions).Concat(TrendRules.Evaluate(everything));

        Assert.All(lines, l => Assert.Null(FindingWording.FirstDisallowed(l.Description)));
    }
}
