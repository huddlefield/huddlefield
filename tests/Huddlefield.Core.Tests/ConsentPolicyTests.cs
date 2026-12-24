namespace Huddlefield.Core.Tests;

public class ConsentPolicyTests
{
    private static readonly Participant Dana = new("dana", "Dana Lee", "P1", ConversationRole.Unknown);
    private static readonly Participant Sam = new("sam", "Sam Ortiz", "P2", ConversationRole.Unknown);
    private static readonly Participant Unknown = new(Participant.UnknownSpeakerId, "Unknown speaker", "P0", ConversationRole.Unknown);

    private static readonly LensDefinition ActionModes = new(
        "action-modes", "m", "medium", "p", "{}", LensRequirements.None, "Action modes", ["move"], ConsentScope.RoleProfile, 1);

    private static readonly LensDefinition Pairs = new(
        "pairs", "m", "medium", "p", "{}", LensRequirements.None, "Pairs", ["builds"], ConsentScope.Pairs, 1);

    private static Session SessionWith(params Participant[] participants) =>
        new("s1", null, null, "test.vtt", null, participants, [], []);

    internal static ConsentRecord Record(ConsentMethod method, params ConsentScope[] scopes) => new(
        Guid.NewGuid(), Guid.NewGuid(), method, scopes.ToHashSet(), new DateOnly(2026, 10, 20), DateTimeOffset.UtcNow, "coach",
        null, null, null, method == ConsentMethod.Verbal ? "Yes." : null);

    private static Dictionary<string, ConsentRecord> Consents(params (Participant Participant, ConsentRecord Record)[] entries) =>
        entries.ToDictionary(e => e.Participant.Id, e => e.Record, StringComparer.Ordinal);

    [Fact]
    public void EveryoneConsented_NothingBlockedOrSkipped()
    {
        var all = Record(ConsentMethod.Verbal, ConsentScope.Group, ConsentScope.RoleProfile);

        var decision = ConsentPolicy.Check(SessionWith(Dana, Sam), Consents((Dana, all), (Sam, all)), [ActionModes]);

        Assert.Empty(decision.Blocked);
        Assert.Empty(decision.SkipsFor("action-modes"));
    }

    [Fact]
    public void NoRecord_Blocks()
    {
        var decision = ConsentPolicy.Check(
            SessionWith(Dana, Sam), Consents((Dana, Record(ConsentMethod.Verbal, ConsentScope.Group))), []);

        var gap = Assert.Single(decision.Blocked);
        Assert.Equal(Sam, gap.Participant);
        Assert.Equal("no consent recorded", gap.Reason);
    }

    [Fact]
    public void Withdrawal_Blocks()
    {
        var decision = ConsentPolicy.Check(
            SessionWith(Dana), Consents((Dana, Record(ConsentMethod.Withdrawal))), []);

        Assert.Equal("withdrew on 2026-10-20", Assert.Single(decision.Blocked).Reason);
    }

    [Fact]
    public void ConsentWithoutGroup_Blocks()
    {
        var decision = ConsentPolicy.Check(
            SessionWith(Dana), Consents((Dana, Record(ConsentMethod.SignedForm, ConsentScope.RoleProfile))), []);

        Assert.Equal("no group consent", Assert.Single(decision.Blocked).Reason);
    }

    [Fact]
    public void UnknownSpeaker_AlwaysBlocks()
    {
        var all = Record(ConsentMethod.Verbal, ConsentScope.Group, ConsentScope.RoleProfile);

        var decision = ConsentPolicy.Check(SessionWith(Dana, Unknown), Consents((Dana, all), (Unknown, all)), []);

        var gap = Assert.Single(decision.Blocked);
        Assert.Equal(Unknown, gap.Participant);
        Assert.Contains("belongs to no person", gap.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void PartialConsent_SkipsOnlyTheLensItDoesNotCover()
    {
        var groupOnly = Record(ConsentMethod.Verbal, ConsentScope.Group);
        var withPairs = Record(ConsentMethod.CoachAttested, ConsentScope.Group, ConsentScope.Pairs, ConsentScope.RoleProfile);

        var decision = ConsentPolicy.Check(SessionWith(Dana, Sam), Consents((Dana, withPairs), (Sam, groupOnly)), [ActionModes, Pairs]);

        Assert.Empty(decision.Blocked);
        Assert.Equal(["Sam Ortiz"], decision.SkipsFor("action-modes").Select(g => g.Participant.DisplayLabel));
        Assert.Equal("no role_profile consent", decision.SkipsFor("action-modes")[0].Reason);
        Assert.Equal(["no pairs consent"], decision.SkipsFor("pairs").Select(g => g.Reason));
    }

    [Theory]
    [InlineData(ConsentMethod.SignedForm)]
    [InlineData(ConsentMethod.Verbal)]
    [InlineData(ConsentMethod.CoachAttested)]
    public void EveryConsentMethod_Counts(ConsentMethod method)
    {
        var record = Record(method, ConsentScope.Group, ConsentScope.RoleProfile);

        var decision = ConsentPolicy.Check(SessionWith(Dana), Consents((Dana, record)), [ActionModes]);

        Assert.Empty(decision.Blocked);
        Assert.Empty(decision.SkipsFor("action-modes"));
    }
}
