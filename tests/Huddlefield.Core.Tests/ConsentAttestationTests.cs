namespace Huddlefield.Core.Tests;

public class ConsentAttestationTests
{
    [Fact]
    public void NoRecordYet_MayBeAttested() => Assert.Null(ConsentAttestation.SkipReason(null));

    [Fact]
    public void EarlierAttestation_MayBeReplaced() => Assert.Null(ConsentAttestation.SkipReason(ConsentMethod.CoachAttested));

    [Theory]
    [InlineData(ConsentMethod.SignedForm, "has their own signed consent")]
    [InlineData(ConsentMethod.Verbal, "has their own verbal consent")]
    [InlineData(ConsentMethod.Withdrawal, "withdrew; only they can change that")]
    public void OwnChoice_AlwaysWins(ConsentMethod method, string reason) =>
        Assert.Equal(reason, ConsentAttestation.SkipReason(method));
}
