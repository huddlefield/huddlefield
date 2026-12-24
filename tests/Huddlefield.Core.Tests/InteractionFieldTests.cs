namespace Huddlefield.Core.Tests;

public class InteractionFieldTests
{
    [Theory]
    [InlineData("AVE", 0, 0, 0)]
    [InlineData("UPF", 1, 1, 1)]
    [InlineData("DNB", -1, -1, -1)]
    [InlineData("NB", 0, -1, -1)]
    [InlineData("D", -1, 0, 0)]
    [InlineData("PF", 0, 1, 1)]
    public void Direction_ReadsEachPole(string code, int floor, int inclusion, int task) =>
        Assert.Equal((floor, inclusion, task), InteractionField.Direction(code));

    [Theory]
    [InlineData("")]
    [InlineData("move")]
    [InlineData("FU")]
    [InlineData("UD")]
    [InlineData("UPFF")]
    [InlineData("ave")]
    public void Direction_IsNullForAnythingElse(string code) =>
        Assert.Null(InteractionField.Direction(code));

    private static LensFinding Act(string participant, string code, int utterance) =>
        new(code, [participant], [$"u{utterance:0000}"], "r", FindingConfidence.Low);

    // The gold labels of lenses/interaction-field/fixtures/01-launch-planning, in transcript order.
    private static readonly LensFinding[] LaunchPlanning =
    [
        Act("maya", "UF", 1), Act("omar", "P", 2), Act("lena", "B", 3), Act("maya", "UF", 4), Act("omar", "D", 5),
        Act("lena", "NB", 6), Act("omar", "DPF", 7), Act("maya", "UF", 8), Act("lena", "DF", 9), Act("omar", "PF", 10),
        Act("lena", "P", 11), Act("maya", "UF", 12), Act("omar", "AVE", 13), Act("lena", "UB", 14), Act("maya", "U", 15),
        Act("lena", "UN", 16), Act("omar", "DN", 17),
    ];

    [Fact]
    public void Positions_CountEveryActOncePerPole()
    {
        var positions = InteractionField.Positions(LaunchPlanning);

        // maya: UF ×4, U → U 5 of 5 = +100 %; no P or N; F 4 of 5 = +80 %.
        Assert.Equal(new FieldPosition("maya", 5, new FieldScore(5, 0), new FieldScore(0, 0), new FieldScore(4, 0)), positions["maya"]);
        // omar: P, D, DPF, PF, AVE, DN → D 3 of 6 = −50 %; P 3, N 1 = +33 %; F 2 = +33 %.
        Assert.Equal(new FieldPosition("omar", 6, new FieldScore(0, 3), new FieldScore(3, 1), new FieldScore(2, 0)), positions["omar"]);
        // lena: B, NB, DF, P, UB, UN → U 2, D 1 = +17 %; P 1, N 2 = −17 %; F 1, B 3 = −33 %.
        Assert.Equal(new FieldPosition("lena", 6, new FieldScore(2, 1), new FieldScore(1, 2), new FieldScore(1, 3)), positions["lena"]);
        Assert.Equal(1.0, positions["maya"].Net(positions["maya"].Floor), 6);
        Assert.Equal(-0.5, positions["omar"].Net(positions["omar"].Floor), 6);
        Assert.Equal(-2.0 / 6, positions["lena"].Net(positions["lena"].Task), 6);
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(5, false)]
    public void Position_IsTentativeBelowFiveActs(int acts, bool tentative)
    {
        var findings = Enumerable.Range(1, acts).Select(i => Act("p1", "UF", i)).ToList();

        var position = InteractionField.Positions(findings)["p1"];

        Assert.Equal(tentative, position.IsTentative);
    }

    [Fact]
    public void Positions_CountAFindingOnceForEachOfItsParticipants()
    {
        var positions = InteractionField.Positions([new LensFinding("UN", ["p1", "p2"], ["u0001"], "r", FindingConfidence.High)]);

        Assert.All(["p1", "p2"], id => Assert.Equal(new FieldPosition(id, 1, new FieldScore(1, 0), new FieldScore(0, 1), new FieldScore(0, 0)), positions[id]));
    }

    [Fact]
    public void Positions_RejectACodeThatIsNotADirection()
    {
        var ex = Assert.Throws<ArgumentException>(() => InteractionField.Positions([Act("p1", "move", 1)]));

        Assert.Contains("'move' is not an interaction-field direction", ex.Message, StringComparison.Ordinal);
    }
}
