namespace Huddlefield.Core.Tests;

public class ConsentNamesTests
{
    [Theory]
    [InlineData(ConsentScope.Group, "group")]
    [InlineData(ConsentScope.RoleProfile, "role_profile")]
    [InlineData(ConsentScope.Pairs, "pairs")]
    [InlineData(ConsentScope.SuggestionsAboutMe, "suggestions_about_me")]
    [InlineData(ConsentScope.TranscriptRetention, "transcript_retention")]
    [InlineData(ConsentScope.ShareTotals, "share_totals")]
    public void Scope_RoundTripsThroughItsName(ConsentScope scope, string name)
    {
        Assert.Equal(name, ConsentNames.Of(scope));
        Assert.True(ConsentNames.TryParseScope(name, out var parsed));
        Assert.Equal(scope, parsed);
    }

    [Fact]
    public void EveryScope_HasAName() =>
        Assert.All(Enum.GetValues<ConsentScope>(), scope => Assert.NotEmpty(ConsentNames.Of(scope)));

    [Theory]
    [InlineData(" Role_Profile ")]
    [InlineData("ROLE_PROFILE")]
    public void ScopeNames_IgnoreCaseAndSpace(string name)
    {
        Assert.True(ConsentNames.TryParseScope(name, out var scope));
        Assert.Equal(ConsentScope.RoleProfile, scope);
    }

    [Theory]
    [InlineData("roleprofile")]
    [InlineData("RoleProfile")]
    [InlineData("personality")]
    [InlineData("")]
    public void UnknownScope_DoesNotParse(string name) => Assert.False(ConsentNames.TryParseScope(name, out _));

    [Theory]
    [InlineData(ConsentMethod.SignedForm, "signed_form")]
    [InlineData(ConsentMethod.Verbal, "verbal")]
    [InlineData(ConsentMethod.Withdrawal, "withdrawal")]
    [InlineData(ConsentMethod.CoachAttested, "coach_attested")]
    public void Method_RoundTripsThroughItsName(ConsentMethod method, string name)
    {
        Assert.Equal(name, ConsentNames.Of(method));
        Assert.True(ConsentNames.TryParseMethod(name, out var parsed));
        Assert.Equal(method, parsed);
    }

    [Fact]
    public void AllScopeNames_AreListedInOrder() =>
        Assert.Equal(["group", "role_profile", "pairs", "suggestions_about_me", "transcript_retention", "share_totals"], ConsentNames.AllScopes);
}
